namespace Morion.Document.Charts;

/// <summary>
/// Supported native DrawingML chart types.
/// </summary>
public enum ChartType
{
    /// <summary>Clustered vertical column chart (<c>barChart</c>, <c>barDir="col"</c>).</summary>
    Column = 0,

    /// <summary>Stacked vertical column chart (<c>barChart</c>, <c>grouping="stacked"</c>).</summary>
    StackedColumn = 1,

    /// <summary>Clustered horizontal bar chart (<c>barChart</c>, <c>barDir="bar"</c>).</summary>
    Bar = 2,

    /// <summary>Standard 2D line chart (<c>lineChart</c>).</summary>
    Line = 3,

    /// <summary>Standard 2D area chart (<c>areaChart</c>).</summary>
    Area = 4,

    /// <summary>2D pie chart (<c>pieChart</c>).</summary>
    Pie = 5,

    /// <summary>2D doughnut chart (<c>doughnutChart</c>).</summary>
    Doughnut = 6,

    /// <summary>100% stacked vertical column chart (<c>barChart</c>, <c>barDir="col"</c>, <c>grouping="percentStacked"</c>).</summary>
    StackedColumn100 = 7,

    /// <summary>100% stacked horizontal bar chart (<c>barChart</c>, <c>barDir="bar"</c>, <c>grouping="percentStacked"</c>).</summary>
    StackedBar100 = 8,

    /// <summary>XY scatter chart (<c>scatterChart</c>) with dual value axes.</summary>
    Scatter = 9,

    /// <summary>Bubble chart (<c>bubbleChart</c>) with X, Y, and bubble size data series.</summary>
    Bubble = 10,

    /// <summary>Radar chart (<c>radarChart</c>).</summary>
    Radar = 11,

    /// <summary>High-Low-Close (3 series) or Open-High-Low-Close (4 series) stock chart (<c>stockChart</c>).</summary>
    Stock = 12,

    /// <summary>Combination chart pairing primary series with secondary-axis series.</summary>
    Combo = 13,

    /// <summary>3D clustered vertical column chart (<c>bar3DChart</c>, <c>barDir="col"</c>).</summary>
    Column3D = 14,

    /// <summary>3D clustered horizontal bar chart (<c>bar3DChart</c>, <c>barDir="bar"</c>).</summary>
    Bar3D = 15,

    /// <summary>3D line chart (<c>line3DChart</c>).</summary>
    Line3D = 16,

    /// <summary>3D pie chart (<c>pie3DChart</c>).</summary>
    Pie3D = 17,

    /// <summary>3D area chart (<c>area3DChart</c>).</summary>
    Area3D = 18,

    /// <summary>2D contour surface chart (<c>surfaceChart</c>).</summary>
    Surface = 19,

    /// <summary>3D surface chart (<c>surface3DChart</c>).</summary>
    Surface3D = 20,

    /// <summary>Pie-of-pie composite chart (<c>ofPieChart</c>, <c>ofPieType="pie"</c>).</summary>
    PieOfPie = 21,

    /// <summary>Bar-of-pie composite chart (<c>ofPieChart</c>, <c>ofPieType="bar"</c>).</summary>
    BarOfPie = 22
}

/// <summary>
/// Legend placement options for native DrawingML charts.
/// </summary>
public enum ChartLegendPosition
{
    /// <summary>Displays the legend below the plot area (<c>b</c>).</summary>
    Bottom = 0,

    /// <summary>Displays the legend above the plot area (<c>t</c>).</summary>
    Top = 1,

    /// <summary>Displays the legend to the left of the plot area (<c>l</c>).</summary>
    Left = 2,

    /// <summary>Displays the legend to the right of the plot area (<c>r</c>).</summary>
    Right = 3,

    /// <summary>Hides the chart legend.</summary>
    None = 4
}

/// <summary>
/// DrawingML chart axis element kinds.
/// </summary>
public enum ChartAxisKind
{
    /// <summary>Category axis (<c>c:catAx</c>).</summary>
    Category = 0,

    /// <summary>Numeric value axis (<c>c:valAx</c>).</summary>
    Value = 1,

    /// <summary>Date/time axis (<c>c:dateAx</c>).</summary>
    Date = 2,

    /// <summary>Series axis (<c>c:serAx</c>).</summary>
    Series = 3
}

/// <summary>
/// ECMA-376 DrawingML trendline regression models (<c>c:trendlineType</c>).
/// </summary>
public enum ChartTrendlineType
{
    /// <summary>Linear regression trendline (<c>linear</c>).</summary>
    Linear = 0,

    /// <summary>Exponential trendline (<c>exp</c>).</summary>
    Exponential = 1,

    /// <summary>Logarithmic trendline (<c>log</c>).</summary>
    Logarithmic = 2,

    /// <summary>Polynomial trendline (<c>poly</c>, order 2..6).</summary>
    Polynomial = 3,

    /// <summary>Power regression trendline (<c>power</c>).</summary>
    Power = 4,

    /// <summary>Moving average trendline (<c>movingAvg</c>, period &gt;= 2).</summary>
    MovingAverage = 5
}

/// <summary>
/// Direction of error bars relative to the plotted data point (<c>c:errBarType</c>).
/// </summary>
public enum ChartErrorBarType
{
    /// <summary>Both positive and negative error bars (<c>both</c>).</summary>
    Both = 0,

    /// <summary>Positive error bars only (<c>plus</c>).</summary>
    Plus = 1,

    /// <summary>Negative error bars only (<c>minus</c>).</summary>
    Minus = 2
}

/// <summary>
/// Calculation mode for error bar magnitudes (<c>c:errValType</c>).
/// </summary>
public enum ChartErrorBarValueType
{
    /// <summary>Fixed numeric offset (<c>fixedVal</c>).</summary>
    FixedValue = 0,

    /// <summary>Percentage of each data point (<c>percentage</c>).</summary>
    Percentage = 1,

    /// <summary>Standard deviation multiplier (<c>stdDev</c>).</summary>
    StandardDeviation = 2,

    /// <summary>Standard error of the series (<c>stdErr</c>).</summary>
    StandardError = 3,

    /// <summary>Explicit per-point custom plus/minus values (<c>cust</c>).</summary>
    Custom = 4
}

/// <summary>
/// Axis orientation for scatter/bubble error bars (<c>c:errDir</c>).
/// </summary>
public enum ChartErrorBarDirection
{
    /// <summary>Vertical Y-axis error bars (<c>y</c>).</summary>
    Y = 0,

    /// <summary>Horizontal X-axis error bars (<c>x</c>).</summary>
    X = 1
}

/// <summary>
/// Rendering styles for XY scatter charts (<c>c:scatterStyle</c>).
/// </summary>
public enum ChartScatterStyle
{
    /// <summary>Straight lines with data markers (<c>lineMarker</c>).</summary>
    LineMarker = 0,

    /// <summary>Data markers only without connecting lines (<c>marker</c>).</summary>
    Marker = 1,

    /// <summary>Straight connecting lines without markers (<c>line</c>).</summary>
    Line = 2,

    /// <summary>Smoothed curves without markers (<c>smooth</c>).</summary>
    Smooth = 3,

    /// <summary>Smoothed curves with data markers (<c>smoothMarker</c>).</summary>
    SmoothMarker = 4,

    /// <summary>No explicit lines or markers (<c>none</c>).</summary>
    None = 5
}

/// <summary>
/// Rendering styles for radar charts (<c>c:radarStyle</c>).
/// </summary>
public enum ChartRadarStyle
{
    /// <summary>Radar lines with data point markers (<c>marker</c>).</summary>
    Marker = 0,

    /// <summary>Standard radar lines without markers (<c>standard</c>).</summary>
    Standard = 1,

    /// <summary>Filled polygon radar areas (<c>filled</c>).</summary>
    Filled = 2
}
