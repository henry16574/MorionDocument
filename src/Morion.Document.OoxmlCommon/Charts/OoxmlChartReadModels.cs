using System;
using System.Collections.Generic;

namespace Morion.Document.Charts;

/// <summary>
/// Rich structured DOM representation parsed from a DrawingML <c>c:chartSpace</c> XML part.
/// </summary>
public sealed class OoxmlChartReadData
{
    /// <summary>Gets the overall chart type (<see cref="ChartType.Combo"/> when multiple plot groups exist).</summary>
    public ChartType ChartType { get; init; } = ChartType.Column;

    /// <summary>Gets the primary plot group's chart type.</summary>
    public ChartType PrimaryChartType { get; init; } = ChartType.Column;

    /// <summary>Gets the secondary plot group's chart type when this chart is a combo chart.</summary>
    public ChartType? SecondaryChartType { get; init; }

    /// <summary>Gets the chart title text, or <see langword="null"/> when omitted or deleted.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the parsed legend placement (<see cref="ChartLegendPosition.None"/> when absent).</summary>
    public ChartLegendPosition LegendPosition { get; init; } = ChartLegendPosition.None;

    /// <summary>Gets a value indicating whether the legend overlays the plot area (<c>c:legend/c:overlay</c>).</summary>
    public bool LegendOverlay { get; init; }

    /// <summary>Gets the primary category labels resolved from the chart's first series.</summary>
    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();

    /// <summary>Gets the category range formula reference (<c>c:cat/c:strRef/c:f</c>), when present.</summary>
    public string? CategoryFormulaRef { get; init; }

    /// <summary>Gets the primary plot series list.</summary>
    public IReadOnlyList<OoxmlChartReadSeries> Series { get; init; } = Array.Empty<OoxmlChartReadSeries>();

    /// <summary>Gets the secondary-axis plot series list (populated for combo charts).</summary>
    public IReadOnlyList<OoxmlChartReadSeries> SecondarySeries { get; init; } = Array.Empty<OoxmlChartReadSeries>();

    /// <summary>Gets all parsed axis definitions (<c>catAx</c>, <c>valAx</c>, <c>dateAx</c>, <c>serAx</c>).</summary>
    public IReadOnlyList<OoxmlChartReadAxis> Axes { get; init; } = Array.Empty<OoxmlChartReadAxis>();

    /// <summary>Gets the primary-axis definitions (<see cref="OoxmlChartReadAxis.IsSecondary"/> is <see langword="false"/>).</summary>
    public IReadOnlyList<OoxmlChartReadAxis> PrimaryAxes { get; init; } = Array.Empty<OoxmlChartReadAxis>();

    /// <summary>Gets the secondary-axis definitions (<see cref="OoxmlChartReadAxis.IsSecondary"/> is <see langword="true"/>).</summary>
    public IReadOnlyList<OoxmlChartReadAxis> SecondaryAxes { get; init; } = Array.Empty<OoxmlChartReadAxis>();

    /// <summary>Gets the relationship ID from <c>c:externalData/@r:id</c>, when present.</summary>
    public string? ExternalDataRelId { get; init; }

    /// <summary>Gets the <c>c:externalData/c:autoUpdate/@val</c> flag, when present.</summary>
    public bool? ExternalDataAutoUpdate { get; init; }

    /// <summary>Gets the doughnut center hole size percentage, when present.</summary>
    public int? HoleSizePercent { get; init; }

    /// <summary>Gets a value indicating whether data labels are enabled on the primary plot.</summary>
    public bool HasDataLabels { get; init; }

    /// <summary>Gets a value indicating whether data labels are enabled on the primary plot (alias for <see cref="HasDataLabels"/>).</summary>
    public bool ShowDataLabels => HasDataLabels;

    /// <summary>Gets a value indicating whether percentage data labels are enabled on the primary plot.</summary>
    public bool ShowDataLabelPercent { get; init; }

    /// <summary>Gets a value indicating whether percentage data labels are enabled (alias for <see cref="ShowDataLabelPercent"/>).</summary>
    public bool DataLabelShowPercent => ShowDataLabelPercent;

    /// <summary>Gets a value indicating whether category name data labels (<c>c:dLbls/c:showCatName</c>) are enabled on the primary plot.</summary>
    public bool DataLabelShowCategory { get; init; }

    /// <summary>Gets a value indicating whether the chart uses the 1904 date system (<c>c:date1904</c>).</summary>
    public bool Date1904 { get; init; }

    /// <summary>Gets the parsed 3D view rotation and perspective configuration (<c>c:view3D</c>), when present.</summary>
    public Chart3DViewOptions? View3D { get; init; }

    /// <summary>Gets the PivotTable source name (<c>c:pivotSource/c:name</c>), when present.</summary>
    public string? PivotSourceName { get; init; }

    /// <summary>Gets the PivotTable source format identifier (<c>c:pivotSource/c:fmtId</c>), or <c>0</c> when absent.</summary>
    public uint PivotSourceFormatId { get; init; }

    /// <summary>Gets the split position threshold (<c>c:ofPieChart/c:splitPos</c>), when present.</summary>
    public double? OfPieSplitPosition { get; init; }

    /// <summary>Gets the relationship ID linking <c>ChartDrawingPart</c> (<c>c:userShapes/@r:id</c>), when present.</summary>
    public string? UserShapesRelId { get; init; }

    /// <summary>Gets the scatter chart style (<c>c:scatterStyle</c>), when present.</summary>
    public ChartScatterStyle? ScatterStyle { get; init; }

    /// <summary>Gets the radar chart style (<c>c:radarStyle</c>), when present.</summary>
    public ChartRadarStyle? RadarStyle { get; init; }

    /// <summary>Gets the bubble scale percentage (<c>c:bubbleScale</c>), when present.</summary>
    public int? BubbleScalePercent { get; init; }

    /// <summary>Gets a value indicating whether the automatic title is deleted (<c>c:autoTitleDeleted</c>).</summary>
    public bool AutoTitleDeleted { get; init; }

    /// <summary>Gets a value indicating whether the chart area uses rounded corners (<c>c:roundedCorners</c>).</summary>
    public bool RoundedCorners { get; init; }

    /// <summary>Gets the chart editing language tag (<c>c:lang/@val</c>), when present.</summary>
    public string? Language { get; init; }

    /// <summary>Gets a value indicating whether only visible cells are plotted (<c>c:plotVisOnly</c>).</summary>
    public bool PlotVisibleOnly { get; init; }

    /// <summary>Gets the blank-cell display mode (<c>c:dispBlanksAs/@val</c>), when present.</summary>
    public string? DisplayBlanksAs { get; init; }

    /// <summary>Gets a value indicating whether the chart includes a 3D floor element (<c>c:floor</c>).</summary>
    public bool HasFloor { get; init; }

    /// <summary>Gets a value indicating whether the chart includes a 3D side wall element (<c>c:sideWall</c>).</summary>
    public bool HasSideWall { get; init; }

    /// <summary>Gets a value indicating whether the chart includes a 3D back wall element (<c>c:backWall</c>).</summary>
    public bool HasBackWall { get; init; }
}

/// <summary>
/// Parsed representation of a single <c>c:ser</c> chart series.
/// </summary>
public sealed class OoxmlChartReadSeries
{
    /// <summary>Gets the series index (<c>c:idx/@val</c>).</summary>
    public int Index { get; init; }

    /// <summary>Gets the series plotting order (<c>c:order/@val</c>).</summary>
    public int Order { get; init; }

    /// <summary>Gets the resolved series display name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the optional Excel cell formula reference for the series name.</summary>
    public string? NameFormulaRef { get; init; }

    /// <summary>Gets the category labels attached to this series.</summary>
    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();

    /// <summary>Gets the optional Excel formula reference for this series' categories.</summary>
    public string? CategoryFormulaRef { get; init; }

    /// <summary>Gets the numeric Y / value points for this series.</summary>
    public IReadOnlyList<double> Values { get; init; } = Array.Empty<double>();

    /// <summary>Gets the optional Excel formula reference for this series' values.</summary>
    public string? ValuesFormulaRef { get; init; }

    /// <summary>Gets the numeric X coordinates for scatter and bubble series.</summary>
    public IReadOnlyList<double> XValues { get; init; } = Array.Empty<double>();

    /// <summary>Gets the optional Excel formula reference for X coordinates.</summary>
    public string? XValuesFormulaRef { get; init; }

    /// <summary>Gets the bubble size values for bubble series.</summary>
    public IReadOnlyList<double> BubbleSizes { get; init; } = Array.Empty<double>();

    /// <summary>Gets the optional Excel formula reference for bubble sizes.</summary>
    public string? BubbleSizesFormulaRef { get; init; }

    /// <summary>Gets the normalized 6-digit RGB hex color parsed from <c>c:spPr</c>, when present.</summary>
    public string? ColorHex { get; init; }

    /// <summary>Gets the normalized 6-digit RGB fill color resolved from series <c>c:spPr</c> or first data point, when present.</summary>
    public string? FillHex { get; init; }

    /// <summary>Gets normalized per-point RGB hex colors parsed from <c>c:dPt/c:spPr</c> (for pie/doughnut/of-pie charts).</summary>
    public IReadOnlyList<string> DataPointColors { get; init; } = Array.Empty<string>();

    /// <summary>Gets the chart type of the plot element owning this series.</summary>
    public ChartType PlotChartType { get; init; }

    /// <summary>Gets a value indicating whether this series belongs to a secondary plot group / axis.</summary>
    public bool IsSecondaryAxis { get; init; }

    /// <summary>Gets the trendlines attached to this series (<c>c:trendline</c>).</summary>
    public IReadOnlyList<ChartTrendlineOptions> Trendlines { get; init; } = Array.Empty<ChartTrendlineOptions>();

    /// <summary>Gets the error bars attached to this series (<c>c:errBars</c>).</summary>
    public IReadOnlyList<ChartErrorBarsOptions> ErrorBars { get; init; } = Array.Empty<ChartErrorBarsOptions>();

    /// <summary>Gets the curve smoothing flag (<c>c:smooth/@val</c>), when present on the series.</summary>
    public bool? Smooth { get; init; }

    /// <summary>Gets the slice explosion percentage (<c>c:explosion/@val</c>), when present on the series.</summary>
    public uint? Explosion { get; init; }

    /// <summary>Gets the negative-value inversion flag (<c>c:invertIfNegative/@val</c>), when present on the series.</summary>
    public bool? InvertIfNegative { get; init; }

    /// <summary>Gets the marker symbol token (<c>c:marker/c:symbol/@val</c>), when present on the series.</summary>
    public string? MarkerSymbol { get; init; }
}

/// <summary>
/// Parsed representation of a DrawingML chart axis (<c>c:catAx</c>, <c>c:valAx</c>, <c>c:dateAx</c>, or <c>c:serAx</c>).
/// </summary>
public sealed class OoxmlChartReadAxis
{
    /// <summary>Gets the axis identifier (<c>c:axId/@val</c>).</summary>
    public uint AxisId { get; init; }

    /// <summary>Gets the axis kind.</summary>
    public ChartAxisKind Kind { get; init; }

    /// <summary>Gets the axis position token (<c>b</c>, <c>l</c>, <c>r</c>, or <c>t</c>).</summary>
    public string Position { get; init; } = string.Empty;

    /// <summary>Gets a value indicating whether the axis is hidden (<c>c:delete/@val="1"</c>).</summary>
    public bool IsDeleted { get; init; }

    /// <summary>Gets a value indicating whether this axis belongs to a secondary plot group or right/top secondary position.</summary>
    public bool IsSecondary { get; init; }

    /// <summary>Gets the optional axis title text.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the optional minimum scale bound (<c>c:scaling/c:min</c>).</summary>
    public double? Min { get; init; }

    /// <summary>Gets the optional minimum scale bound (alias for <see cref="Min"/>).</summary>
    public double? AxisMin => Min;

    /// <summary>Gets the optional maximum scale bound (<c>c:scaling/c:max</c>).</summary>
    public double? Max { get; init; }

    /// <summary>Gets the optional maximum scale bound (alias for <see cref="Max"/>).</summary>
    public double? AxisMax => Max;

    /// <summary>Gets the optional major unit spacing (<c>c:majorUnit</c>).</summary>
    public double? MajorUnit { get; init; }

    /// <summary>Gets the optional logarithmic base (<c>c:scaling/c:logBase</c>).</summary>
    public double? LogBase { get; init; }

    /// <summary>Gets the optional number format code (<c>c:numFmt/@formatCode</c>).</summary>
    public string? NumberFormatCode { get; init; }

    /// <summary>Gets a value indicating whether this axis is a date axis (<c>c:dateAx</c>).</summary>
    public bool UseDateAxis => Kind == ChartAxisKind.Date;

    /// <summary>Gets a value indicating whether major gridlines (<c>c:majorGridlines</c>) are present on this axis.</summary>
    public bool HasMajorGridlines { get; init; }

    /// <summary>Gets the crossing axis ID (<c>c:crossAx/@val</c>), when present.</summary>
    public uint? CrossAxisId { get; init; }

    /// <summary>Gets the axis crossing placement (<c>c:crosses/@val</c>), when present.</summary>
    public string? Crosses { get; init; }
}
