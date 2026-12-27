using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Charts;

/// <summary>
/// Pure-BCL reader that parses ECMA-376 DrawingML <c>c:chartSpace</c> XML documents and
/// <c>c:userShapes</c> drawing overlays into structured DOM models supporting full Read/Write parity
/// across all 2D, 3D, Surface, Of-Pie, Combo, and PivotChart types.
/// </summary>
public static partial class OoxmlChartReader
{
    /// <summary>
    /// Reads a DrawingML <c>c:chartSpace</c> from UTF-8 XML bytes.
    /// </summary>
    public static OoxmlChartReadData Read(ReadOnlySpan<byte> utf8Xml)
    {
        if (utf8Xml.IsEmpty)
        {
            throw new InvalidDataException("Chart XML payload cannot be empty.");
        }

        using var ms = new MemoryStream(utf8Xml.ToArray(), writable: false);
        return Read(OoxmlXmlSecurity.LoadSecureXDocument(ms));
    }

    /// <summary>
    /// Reads a DrawingML <c>c:chartSpace</c> from a <see cref="Stream"/>.
    /// </summary>
    public static OoxmlChartReadData Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Read(OoxmlXmlSecurity.LoadSecureXDocument(stream));
    }

    /// <summary>
    /// Reads a DrawingML <c>c:chartSpace</c> from an <see cref="XDocument"/>.
    /// </summary>
    public static OoxmlChartReadData Read(XDocument chartSpaceDoc)
    {
        ArgumentNullException.ThrowIfNull(chartSpaceDoc);
        XElement root = chartSpaceDoc.Root
            ?? throw new InvalidDataException("Chart XML document is missing a root element.");

        if (!string.Equals(root.Name.LocalName, "chartSpace", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Expected <chartSpace> root element, but found <{root.Name.LocalName}>.");
        }

        XElement? chartEl = Child(root, "chart")
            ?? throw new InvalidDataException("<chartSpace> is missing required <chart> element.");
        XElement? plotArea = Child(chartEl, "plotArea")
            ?? throw new InvalidDataException("<chart> is missing required <plotArea> element.");

        bool date1904 = ParseBoolVal(Child(root, "date1904"), defaultValue: false);
        string? language = (string?)Child(root, "lang")?.Attribute("val");
        bool roundedCorners = ParseBoolVal(Child(root, "roundedCorners"), defaultValue: false);
        (string? pivotSourceName, uint pivotSourceFormatId) = ParsePivotSource(Child(root, "pivotSource"));
        string? userShapesRelId = ExtractRelIdAttribute(Child(root, "userShapes"));

        string? title = ExtractTitle(chartEl);
        bool autoTitleDeleted = ParseBoolVal(Child(chartEl, "autoTitleDeleted"), defaultValue: false);
        Chart3DViewOptions? view3D = ParseView3D(Child(chartEl, "view3D"));
        bool hasFloor = Child(chartEl, "floor") is not null;
        bool hasSideWall = Child(chartEl, "sideWall") is not null;
        bool hasBackWall = Child(chartEl, "backWall") is not null;
        (ChartLegendPosition legendPos, bool legendOverlay) = ParseLegend(Child(chartEl, "legend"));
        bool plotVisibleOnly = ParseBoolVal(Child(chartEl, "plotVisOnly"), defaultValue: false);
        string? dispBlanksAs = (string?)Child(chartEl, "dispBlanksAs")?.Attribute("val");
        (string? externalRelId, bool? externalAutoUpdate) = ParseExternalData(Child(root, "externalData"));

        List<XElement> plotElements = plotArea.Elements().Where(IsPlotElement).ToList();
        if (plotElements.Count == 0)
        {
            throw new InvalidDataException("<plotArea> does not contain any supported DrawingML chart plot element.");
        }

        var primarySeries = new List<OoxmlChartReadSeries>();
        var secondarySeries = new List<OoxmlChartReadSeries>();
        var secondaryAxisIds = new HashSet<uint>();

        XElement primaryPlot = plotElements[0];
        ChartType primaryType = DetectPlotChartType(primaryPlot);
        ChartType? secondaryType = null;
        int? holeSize = ParseOptionalIntVal(Child(primaryPlot, "holeSize"));
        double? ofPieSplitPosition = ParseOptionalDoubleVal(Child(primaryPlot, "splitPos"));
        ChartScatterStyle? scatterStyle = ParseScatterStyle(Child(primaryPlot, "scatterStyle"));
        ChartRadarStyle? radarStyle = ParseRadarStyle(Child(primaryPlot, "radarStyle"));
        int? bubbleScalePercent = ParseOptionalIntVal(Child(primaryPlot, "bubbleScale"));
        (bool hasDataLabels, bool showPercent, bool showCategory) = ParseDataLabels(Child(primaryPlot, "dLbls"));

        ParsePlotSeries(primaryPlot, primaryType, isSecondary: false, primarySeries);

        for (int p = 1; p < plotElements.Count; p++)
        {
            XElement secPlot = plotElements[p];
            ChartType secKind = DetectPlotChartType(secPlot);
            secondaryType ??= secKind;

            foreach (XElement axIdEl in Children(secPlot, "axId"))
            {
                if (TryParseUIntVal(axIdEl, out uint id))
                {
                    secondaryAxisIds.Add(id);
                }
            }

            ParsePlotSeries(secPlot, secKind, isSecondary: true, secondarySeries);
        }

        List<OoxmlChartReadAxis> axes = ParseAxes(plotArea, secondaryAxisIds);
        var primaryAxes = new List<OoxmlChartReadAxis>(axes.Count);
        var secondaryAxes = new List<OoxmlChartReadAxis>();
        for (int i = 0; i < axes.Count; i++)
        {
            if (axes[i].IsSecondary)
            {
                secondaryAxes.Add(axes[i]);
            }
            else
            {
                primaryAxes.Add(axes[i]);
            }
        }

        IReadOnlyList<string> primaryCategories = primarySeries.Count > 0
            ? primarySeries[0].Categories
            : Array.Empty<string>();
        string? primaryCatFormula = primarySeries.Count > 0
            ? primarySeries[0].CategoryFormulaRef
            : null;

        ChartType effectiveType = plotElements.Count > 1 ? ChartType.Combo : primaryType;

        return new OoxmlChartReadData
        {
            ChartType = effectiveType,
            PrimaryChartType = primaryType,
            SecondaryChartType = secondaryType,
            Title = title,
            LegendPosition = legendPos,
            LegendOverlay = legendOverlay,
            Categories = primaryCategories,
            CategoryFormulaRef = primaryCatFormula,
            Series = primarySeries,
            SecondarySeries = secondarySeries,
            Axes = axes,
            PrimaryAxes = primaryAxes,
            SecondaryAxes = secondaryAxes,
            ExternalDataRelId = externalRelId,
            ExternalDataAutoUpdate = externalAutoUpdate,
            HoleSizePercent = holeSize,
            HasDataLabels = hasDataLabels,
            ShowDataLabelPercent = showPercent,
            DataLabelShowCategory = showCategory,
            Date1904 = date1904,
            View3D = view3D,
            PivotSourceName = pivotSourceName,
            PivotSourceFormatId = pivotSourceFormatId,
            OfPieSplitPosition = ofPieSplitPosition,
            UserShapesRelId = userShapesRelId,
            ScatterStyle = scatterStyle,
            RadarStyle = radarStyle,
            BubbleScalePercent = bubbleScalePercent,
            AutoTitleDeleted = autoTitleDeleted,
            RoundedCorners = roundedCorners,
            Language = language,
            PlotVisibleOnly = plotVisibleOnly,
            DisplayBlanksAs = dispBlanksAs,
            HasFloor = hasFloor,
            HasSideWall = hasSideWall,
            HasBackWall = hasBackWall
        };
    }

    private static bool IsPlotElement(XElement el) => el.Name.LocalName is
        "barChart" or "bar3DChart" or "lineChart" or "line3DChart" or "areaChart" or "area3DChart" or
        "pieChart" or "pie3DChart" or "doughnutChart" or "ofPieChart" or "scatterChart" or "bubbleChart" or
        "radarChart" or "stockChart" or "surfaceChart" or "surface3DChart";

    private static ChartType DetectPlotChartType(XElement plotEl) => plotEl.Name.LocalName switch
    {
        "barChart" => DetectBarChartType(plotEl),
        "bar3DChart" => DetectBar3DChartType(plotEl),
        "lineChart" => ChartType.Line,
        "line3DChart" => ChartType.Line3D,
        "areaChart" => ChartType.Area,
        "area3DChart" => ChartType.Area3D,
        "pieChart" => ChartType.Pie,
        "pie3DChart" => ChartType.Pie3D,
        "doughnutChart" => ChartType.Doughnut,
        "ofPieChart" => DetectOfPieChartType(plotEl),
        "scatterChart" => ChartType.Scatter,
        "bubbleChart" => ChartType.Bubble,
        "radarChart" => ChartType.Radar,
        "stockChart" => ChartType.Stock,
        "surfaceChart" => ChartType.Surface,
        "surface3DChart" => ChartType.Surface3D,
        _ => ChartType.Column
    };

    private static ChartType DetectBar3DChartType(XElement bar3DPlot)
    {
        string barDir = (string?)Child(bar3DPlot, "barDir")?.Attribute("val") ?? "col";
        return string.Equals(barDir, "bar", StringComparison.OrdinalIgnoreCase)
            ? ChartType.Bar3D
            : ChartType.Column3D;
    }

    private static ChartType DetectOfPieChartType(XElement ofPiePlot)
    {
        string ofPieType = (string?)Child(ofPiePlot, "ofPieType")?.Attribute("val") ?? "pie";
        return string.Equals(ofPieType, "bar", StringComparison.OrdinalIgnoreCase)
            ? ChartType.BarOfPie
            : ChartType.PieOfPie;
    }

    private static ChartType DetectBarChartType(XElement barPlot)
    {
        string barDir = (string?)Child(barPlot, "barDir")?.Attribute("val") ?? "col";
        string grouping = (string?)Child(barPlot, "grouping")?.Attribute("val") ?? "clustered";
        bool horizontal = string.Equals(barDir, "bar", StringComparison.OrdinalIgnoreCase);

        if (string.Equals(grouping, "percentStacked", StringComparison.OrdinalIgnoreCase))
        {
            return horizontal ? ChartType.StackedBar100 : ChartType.StackedColumn100;
        }

        if (string.Equals(grouping, "stacked", StringComparison.OrdinalIgnoreCase))
        {
            return horizontal ? ChartType.Bar : ChartType.StackedColumn;
        }

        return horizontal ? ChartType.Bar : ChartType.Column;
    }

    private static void ParsePlotSeries(
        XElement plotEl,
        ChartType plotType,
        bool isSecondary,
        List<OoxmlChartReadSeries> destination)
    {
        int fallbackIdx = destination.Count;
        foreach (XElement ser in Children(plotEl, "ser"))
        {
            int idx = ParseOptionalIntVal(Child(ser, "idx")) ?? fallbackIdx;
            int order = ParseOptionalIntVal(Child(ser, "order")) ?? idx;
            (string name, string? nameFormula) = ParseSeriesName(Child(ser, "tx"), idx);

            IReadOnlyList<string> categories = Array.Empty<string>();
            string? catFormula = null;
            IReadOnlyList<double> values = Array.Empty<double>();
            string? valFormula = null;
            IReadOnlyList<double> xValues = Array.Empty<double>();
            string? xFormula = null;
            IReadOnlyList<double> bubbleSizes = Array.Empty<double>();
            string? bubbleFormula = null;

            if (plotType is ChartType.Scatter or ChartType.Bubble)
            {
                (xValues, xFormula) = ParseNumericDataSource(Child(ser, "xVal"));
                (values, valFormula) = ParseNumericDataSource(Child(ser, "yVal"));
                if (plotType == ChartType.Bubble)
                {
                    (bubbleSizes, bubbleFormula) = ParseNumericDataSource(Child(ser, "bubbleSize"));
                }
            }
            else
            {
                (categories, catFormula) = ParseCategoryDataSource(Child(ser, "cat"));
                (values, valFormula) = ParseNumericDataSource(Child(ser, "val"));
            }

            XElement? spPr = Child(ser, "spPr");
            string? colorHex = ExtractSeriesColorHex(spPr);
            List<string> dPtColors = ParseDataPointColors(ser);
            string? fillHex = ExtractDirectSolidFillHex(spPr)
                ?? colorHex
                ?? (dPtColors.Count > 0 ? dPtColors[0] : null);
            List<ChartTrendlineOptions> trendlines = ParseTrendlines(ser);
            List<ChartErrorBarsOptions> errorBars = ParseErrorBars(ser);
            XElement? smoothEl = Child(ser, "smooth");
            bool? smooth = smoothEl is not null ? ParseBoolVal(smoothEl, defaultValue: true) : null;
            uint? explosion = TryParseUIntVal(Child(ser, "explosion"), out uint parsedExp) ? parsedExp : null;
            XElement? invertEl = Child(ser, "invertIfNegative");
            bool? invertIfNegative = invertEl is not null ? ParseBoolVal(invertEl, defaultValue: false) : null;
            string? markerSymbol = (string?)Child(Child(ser, "marker"), "symbol")?.Attribute("val");

            destination.Add(new OoxmlChartReadSeries
            {
                Index = idx,
                Order = order,
                Name = name,
                NameFormulaRef = nameFormula,
                Categories = categories,
                CategoryFormulaRef = catFormula,
                Values = values,
                ValuesFormulaRef = valFormula,
                XValues = xValues,
                XValuesFormulaRef = xFormula,
                BubbleSizes = bubbleSizes,
                BubbleSizesFormulaRef = bubbleFormula,
                ColorHex = colorHex,
                FillHex = fillHex,
                DataPointColors = dPtColors,
                PlotChartType = plotType,
                IsSecondaryAxis = isSecondary,
                Trendlines = trendlines,
                ErrorBars = errorBars,
                Smooth = smooth,
                Explosion = explosion,
                InvertIfNegative = invertIfNegative,
                MarkerSymbol = markerSymbol
            });

            fallbackIdx++;
        }
    }

    private static List<OoxmlChartReadAxis> ParseAxes(XElement plotArea, HashSet<uint> secondaryAxisIds)
    {
        var axes = new List<OoxmlChartReadAxis>();
        foreach (XElement el in plotArea.Elements())
        {
            ChartAxisKind? kind = el.Name.LocalName switch
            {
                "catAx" => ChartAxisKind.Category,
                "valAx" => ChartAxisKind.Value,
                "dateAx" => ChartAxisKind.Date,
                "serAx" => ChartAxisKind.Series,
                _ => null
            };

            if (!kind.HasValue)
            {
                continue;
            }

            uint axisId = TryParseUIntVal(Child(el, "axId"), out uint parsedAxisId) ? parsedAxisId : 0u;
            string axPos = (string?)Child(el, "axPos")?.Attribute("val") ?? string.Empty;
            bool isDeleted = ParseBoolVal(Child(el, "delete"), defaultValue: false);
            bool isSecondary = secondaryAxisIds.Contains(axisId) ||
                string.Equals(axPos, "r", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(axPos, "t", StringComparison.OrdinalIgnoreCase);

            XElement? scaling = Child(el, "scaling");
            double? min = ParseOptionalDoubleVal(Child(scaling, "min"));
            double? max = ParseOptionalDoubleVal(Child(scaling, "max"));
            double? logBase = ParseOptionalDoubleVal(Child(scaling, "logBase"));
            double? majorUnit = ParseOptionalDoubleVal(Child(el, "majorUnit"));
            string? numFmt = (string?)Child(el, "numFmt")?.Attribute("formatCode");
            string? title = ExtractTitle(el);
            bool hasMajorGridlines = Child(el, "majorGridlines") is not null;
            uint? crossAx = TryParseUIntVal(Child(el, "crossAx"), out uint parsedCross) ? parsedCross : null;
            string? crosses = (string?)Child(el, "crosses")?.Attribute("val");

            axes.Add(new OoxmlChartReadAxis
            {
                AxisId = axisId,
                Kind = kind.Value,
                Position = axPos,
                IsDeleted = isDeleted,
                IsSecondary = isSecondary,
                Title = title,
                Min = min,
                Max = max,
                MajorUnit = majorUnit,
                LogBase = logBase,
                NumberFormatCode = numFmt,
                HasMajorGridlines = hasMajorGridlines,
                CrossAxisId = crossAx,
                Crosses = crosses
            });
        }

        return axes;
    }

    private static (string Name, string? FormulaRef) ParseSeriesName(XElement? txEl, int idx)
    {
        if (txEl is null)
        {
            return (string.Create(CultureInfo.InvariantCulture, $"Series {idx + 1}"), null);
        }

        XElement? strRef = Child(txEl, "strRef");
        if (strRef is not null)
        {
            string? formula = Child(strRef, "f")?.Value;
            string? cached = Child(Child(strRef, "strCache"), "pt") is { } pt
                ? Child(pt, "v")?.Value
                : null;
            return (cached ?? string.Empty, string.IsNullOrWhiteSpace(formula) ? null : formula);
        }

        string? literal = Child(txEl, "v")?.Value;
        return (literal ?? string.Empty, null);
    }

    private static (IReadOnlyList<string> Items, string? FormulaRef) ParseCategoryDataSource(XElement? catEl)
    {
        if (catEl is null)
        {
            return (Array.Empty<string>(), null);
        }

        string? formula = catEl.Descendants().FirstOrDefault(e => e.Name.LocalName == "f")?.Value;
        XElement? ptsContainer = catEl.Descendants().FirstOrDefault(e =>
            e.Name.LocalName is "strCache" or "strLit" or "numCache" or "numLit");

        if (ptsContainer is null)
        {
            return (Array.Empty<string>(), string.IsNullOrWhiteSpace(formula) ? null : formula);
        }

        var items = new List<string>();
        foreach (XElement pt in Children(ptsContainer, "pt").OrderBy(ParsePtIdx))
        {
            items.Add(Child(pt, "v")?.Value ?? string.Empty);
        }

        return (items, string.IsNullOrWhiteSpace(formula) ? null : formula);
    }

    private static (IReadOnlyList<double> Values, string? FormulaRef) ParseNumericDataSource(XElement? numEl)
    {
        if (numEl is null)
        {
            return (Array.Empty<double>(), null);
        }

        string? formula = numEl.Descendants().FirstOrDefault(e => e.Name.LocalName == "f")?.Value;
        XElement? ptsContainer = numEl.Descendants().FirstOrDefault(e =>
            e.Name.LocalName is "numCache" or "numLit");

        if (ptsContainer is null)
        {
            return (Array.Empty<double>(), string.IsNullOrWhiteSpace(formula) ? null : formula);
        }

        var values = new List<double>();
        foreach (XElement pt in Children(ptsContainer, "pt").OrderBy(ParsePtIdx))
        {
            string? raw = Child(pt, "v")?.Value;
            values.Add(double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d)
                ? d
                : 0.0);
        }

        return (values, string.IsNullOrWhiteSpace(formula) ? null : formula);
    }

    private static List<ChartTrendlineOptions> ParseTrendlines(XElement ser)
    {
        var list = new List<ChartTrendlineOptions>();
        foreach (XElement tl in Children(ser, "trendline"))
        {
            string? typeRaw = (string?)Child(tl, "trendlineType")?.Attribute("val");
            ChartTrendlineType type = typeRaw switch
            {
                "exp" => ChartTrendlineType.Exponential,
                "log" => ChartTrendlineType.Logarithmic,
                "poly" => ChartTrendlineType.Polynomial,
                "power" => ChartTrendlineType.Power,
                "movingAvg" => ChartTrendlineType.MovingAverage,
                _ => ChartTrendlineType.Linear
            };

            list.Add(new ChartTrendlineOptions
            {
                Type = type,
                Name = Child(tl, "name")?.Value,
                Order = ParseOptionalIntVal(Child(tl, "order")) ?? 2,
                Period = ParseOptionalIntVal(Child(tl, "period")) ?? 2,
                Forward = ParseOptionalDoubleVal(Child(tl, "forward")),
                Backward = ParseOptionalDoubleVal(Child(tl, "backward")),
                Intercept = ParseOptionalDoubleVal(Child(tl, "intercept")),
                DisplayRSquared = ParseBoolVal(Child(tl, "dispRSqr"), defaultValue: false),
                DisplayEquation = ParseBoolVal(Child(tl, "dispEq"), defaultValue: false),
                ColorHex = ExtractSeriesColorHex(Child(tl, "spPr"))
            });
        }

        return list;
    }

    private static List<ChartErrorBarsOptions> ParseErrorBars(XElement ser)
    {
        var list = new List<ChartErrorBarsOptions>();
        foreach (XElement eb in Children(ser, "errBars"))
        {
            string? dirRaw = (string?)Child(eb, "errDir")?.Attribute("val");
            ChartErrorBarDirection? dir = dirRaw switch
            {
                "x" => ChartErrorBarDirection.X,
                "y" => ChartErrorBarDirection.Y,
                _ => null
            };

            ChartErrorBarType barType = (string?)Child(eb, "errBarType")?.Attribute("val") switch
            {
                "plus" => ChartErrorBarType.Plus,
                "minus" => ChartErrorBarType.Minus,
                _ => ChartErrorBarType.Both
            };

            ChartErrorBarValueType valType = (string?)Child(eb, "errValType")?.Attribute("val") switch
            {
                "percentage" => ChartErrorBarValueType.Percentage,
                "stdDev" => ChartErrorBarValueType.StandardDeviation,
                "stdErr" => ChartErrorBarValueType.StandardError,
                "cust" => ChartErrorBarValueType.Custom,
                _ => ChartErrorBarValueType.FixedValue
            };

            (IReadOnlyList<double> plusVals, _) = ParseNumericDataSource(Child(eb, "plus"));
            (IReadOnlyList<double> minusVals, _) = ParseNumericDataSource(Child(eb, "minus"));

            list.Add(new ChartErrorBarsOptions
            {
                Direction = dir,
                BarType = barType,
                ValueType = valType,
                Value = ParseOptionalDoubleVal(Child(eb, "val")) ?? 0.0,
                NoEndCap = ParseBoolVal(Child(eb, "noEndCap"), defaultValue: false),
                CustomPlusValues = plusVals.Count > 0 ? plusVals : null,
                CustomMinusValues = minusVals.Count > 0 ? minusVals : null
            });
        }

        return list;
    }

    private static (ChartLegendPosition Position, bool Overlay) ParseLegend(XElement? legendEl)
    {
        if (legendEl is null)
        {
            return (ChartLegendPosition.None, false);
        }

        ChartLegendPosition pos = (string?)Child(legendEl, "legendPos")?.Attribute("val") switch
        {
            "t" => ChartLegendPosition.Top,
            "l" => ChartLegendPosition.Left,
            "r" => ChartLegendPosition.Right,
            _ => ChartLegendPosition.Bottom
        };

        bool overlay = ParseBoolVal(Child(legendEl, "overlay"), defaultValue: false);
        return (pos, overlay);
    }

    private static (bool HasLabels, bool ShowPercent, bool ShowCategory) ParseDataLabels(XElement? dLbls)
    {
        if (dLbls is null)
        {
            return (false, false, false);
        }

        bool showVal = ParseBoolVal(Child(dLbls, "showVal"), defaultValue: false);
        bool showPct = ParseBoolVal(Child(dLbls, "showPercent"), defaultValue: false);
        bool showCat = ParseBoolVal(Child(dLbls, "showCatName"), defaultValue: false);
        bool showSer = ParseBoolVal(Child(dLbls, "showSerName"), defaultValue: false);
        bool showBubble = ParseBoolVal(Child(dLbls, "showBubbleSize"), defaultValue: false);
        return (showVal || showPct || showCat || showSer || showBubble, showPct, showCat);
    }

    private static Chart3DViewOptions? ParseView3D(XElement? view3DEl)
    {
        if (view3DEl is null)
        {
            return null;
        }

        return new Chart3DViewOptions
        {
            RotX = ParseOptionalIntVal(Child(view3DEl, "rotX")) ?? 15,
            RotY = ParseOptionalIntVal(Child(view3DEl, "rotY")) ?? 20,
            Perspective = ParseOptionalIntVal(Child(view3DEl, "perspective")) ?? 30,
            RightAngleAxes = ParseBoolVal(Child(view3DEl, "rAngAx"), defaultValue: true)
        };
    }

    private static (string? Name, uint FormatId) ParsePivotSource(XElement? pivotSourceEl)
    {
        if (pivotSourceEl is null)
        {
            return (null, 0u);
        }

        string? name = Child(pivotSourceEl, "name")?.Value;
        uint fmtId = TryParseUIntVal(Child(pivotSourceEl, "fmtId"), out uint parsed) ? parsed : 0u;
        return (string.IsNullOrWhiteSpace(name) ? null : name, fmtId);
    }

    private static ChartScatterStyle? ParseScatterStyle(XElement? scatterStyleEl)
    {
        string? raw = (string?)scatterStyleEl?.Attribute("val");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return raw switch
        {
            "marker" => ChartScatterStyle.Marker,
            "line" => ChartScatterStyle.Line,
            "smooth" => ChartScatterStyle.Smooth,
            "smoothMarker" => ChartScatterStyle.SmoothMarker,
            "none" => ChartScatterStyle.None,
            _ => ChartScatterStyle.LineMarker
        };
    }

    private static ChartRadarStyle? ParseRadarStyle(XElement? radarStyleEl)
    {
        string? raw = (string?)radarStyleEl?.Attribute("val");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return raw switch
        {
            "standard" => ChartRadarStyle.Standard,
            "filled" => ChartRadarStyle.Filled,
            _ => ChartRadarStyle.Marker
        };
    }

    private static (string? RelId, bool? AutoUpdate) ParseExternalData(XElement? extData)
    {
        if (extData is null)
        {
            return (null, null);
        }

        string? relId = ExtractRelIdAttribute(extData);
        XElement? autoUpdateEl = Child(extData, "autoUpdate");
        bool? autoUpdate = autoUpdateEl is not null ? ParseBoolVal(autoUpdateEl, defaultValue: false) : null;
        return (relId, autoUpdate);
    }

    private static string? ExtractRelIdAttribute(XElement? element)
    {
        if (element is null)
        {
            return null;
        }

        string? relId = (string?)element.Attributes().FirstOrDefault(a =>
            a.Name.LocalName == "id" &&
            string.Equals(a.Name.NamespaceName, "http://schemas.openxmlformats.org/officeDocument/2006/relationships", StringComparison.Ordinal))
            ?? (string?)element.Attributes().FirstOrDefault(a => a.Name.LocalName == "id");
        return string.IsNullOrWhiteSpace(relId) ? null : relId;
    }

    private static List<string> ParseDataPointColors(XElement ser)
    {
        var colors = new List<string>();
        foreach (XElement dPt in Children(ser, "dPt").OrderBy(ParsePtIdx))
        {
            string? hex = ExtractDirectSolidFillHex(Child(dPt, "spPr"));
            if (!string.IsNullOrEmpty(hex))
            {
                colors.Add(hex);
            }
        }

        return colors;
    }

    private static string? ExtractDirectSolidFillHex(XElement? spPr)
    {
        XElement? solidFill = Child(spPr, "solidFill");
        string? raw = (string?)Child(solidFill, "srgbClr")?.Attribute("val");
        return DocumentColor.TryNormalizeHex(raw, out string norm) ? norm : null;
    }

    private static string? ExtractTitle(XElement? container)
    {
        XElement? titleEl = Child(container, "title");
        if (titleEl is null)
        {
            return null;
        }

        XElement? rich = titleEl.Descendants().FirstOrDefault(e => e.Name.LocalName == "rich");
        if (rich is not null)
        {
            List<string> lines = new();
            foreach (XElement p in Children(rich, "p"))
            {
                string line = string.Concat(p.Descendants().Where(e => e.Name.LocalName == "t").Select(t => t.Value));
                lines.Add(line);
            }

            string joined = string.Join('\n', lines);
            if (!string.IsNullOrWhiteSpace(joined))
            {
                return joined;
            }
        }

        string? v = titleEl.Descendants().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
        return string.IsNullOrWhiteSpace(v) ? null : v;
    }

    private static string? ExtractSeriesColorHex(XElement? spPr)
    {
        string? raw = spPr?.Descendants().FirstOrDefault(e => e.Name.LocalName == "srgbClr")?.Attribute("val")?.Value;
        return DocumentColor.TryNormalizeHex(raw, out string norm) ? norm : null;
    }

    private static XElement? Child(XElement? parent, string localName) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    private static IEnumerable<XElement> Children(XElement? parent, string localName) =>
        parent is null ? Array.Empty<XElement>() : parent.Elements().Where(e => e.Name.LocalName == localName);

    private static int ParsePtIdx(XElement pt) =>
        int.TryParse((string?)pt.Attribute("idx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) ? idx : 0;

    private static int? ParseOptionalIntVal(XElement? el) =>
        int.TryParse((string?)el?.Attribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : null;

    private static bool TryParseUIntVal(XElement? el, out uint value) =>
        uint.TryParse((string?)el?.Attribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static double? ParseOptionalDoubleVal(XElement? el) =>
        double.TryParse((string?)el?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d)
            ? d
            : null;

    private static bool ParseBoolVal(XElement? el, bool defaultValue)
    {
        string? raw = (string?)el?.Attribute("val");
        if (string.IsNullOrWhiteSpace(raw))
        {
            return el is not null ? true : defaultValue;
        }

        return raw.Equals("1", StringComparison.Ordinal) || raw.Equals("true", StringComparison.OrdinalIgnoreCase);
    }
}
