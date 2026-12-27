using System;
using System.Collections.Generic;

namespace Morion.Document.Charts;

/// <summary>
/// Immutable scaling, formatting, and axis type configuration for a DrawingML chart axis.
/// </summary>
public sealed record ChartAxisOptions
{
    /// <summary>Gets the optional axis title text.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the optional minimum axis bound (<c>c:scaling/c:min</c>).</summary>
    public double? AxisMin { get; init; }

    /// <summary>Gets the optional maximum axis bound (<c>c:scaling/c:max</c>).</summary>
    public double? AxisMax { get; init; }

    /// <summary>Gets the optional major gridline / tick spacing (<c>c:majorUnit</c>, must be &gt; 0).</summary>
    public double? MajorUnit { get; init; }

    /// <summary>Gets the optional logarithmic scale base (<c>c:scaling/c:logBase</c>, valid range 2..1000).</summary>
    public double? LogBase { get; init; }

    /// <summary>Gets the optional Excel number format code (<c>c:numFmt/@formatCode</c>).</summary>
    public string? NumberFormatCode { get; init; }

    /// <summary>Gets a value indicating whether to emit <c>c:dateAx</c> instead of <c>c:catAx</c>.</summary>
    public bool UseDateAxis { get; init; }

    /// <summary>
    /// Gets an optional override indicating whether major gridlines (<c>c:majorGridlines</c>) are emitted on this axis.
    /// When <see langword="null"/>, standard chart defaults apply.
    /// </summary>
    public bool? HasMajorGridlines { get; init; }
}

/// <summary>
/// Fluent builder for configuring <see cref="ChartAxisOptions"/>.
/// </summary>
public sealed class ChartAxisOptionsBuilder
{
    private string? _title;
    private double? _min;
    private double? _max;
    private double? _majorUnit;
    private double? _logBase;
    private string? _numberFormatCode;
    private bool _useDateAxis;
    private bool? _hasMajorGridlines;

    /// <summary>Sets the axis title text.</summary>
    public ChartAxisOptionsBuilder Title(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        _title = OoxmlXmlSecurity.StripInvalidXmlChars(title);
        return this;
    }

    /// <summary>Sets the minimum axis bound (<c>c:scaling/c:min</c>).</summary>
    public ChartAxisOptionsBuilder Min(double min)
    {
        if (!double.IsFinite(min))
        {
            throw new ArgumentOutOfRangeException(nameof(min), min, "Axis minimum must be a finite number.");
        }

        _min = min;
        return this;
    }

    /// <summary>Sets the maximum axis bound (<c>c:scaling/c:max</c>).</summary>
    public ChartAxisOptionsBuilder Max(double max)
    {
        if (!double.IsFinite(max))
        {
            throw new ArgumentOutOfRangeException(nameof(max), max, "Axis maximum must be a finite number.");
        }

        _max = max;
        return this;
    }

    /// <summary>Sets the major unit interval (<c>c:majorUnit</c>, must be finite and greater than 0).</summary>
    public ChartAxisOptionsBuilder MajorUnit(double unit)
    {
        if (!double.IsFinite(unit) || unit <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(unit), unit, "Axis major unit must be a finite number greater than 0.");
        }

        _majorUnit = unit;
        return this;
    }

    /// <summary>Sets the logarithmic base (<c>c:scaling/c:logBase</c>, ECMA-376 valid range 2..1000).</summary>
    public ChartAxisOptionsBuilder LogBase(double logBase)
    {
        if (!double.IsFinite(logBase) || logBase < 2.0 || logBase > 1000.0)
        {
            throw new ArgumentOutOfRangeException(nameof(logBase), logBase, "Logarithmic base must be between 2 and 1000.");
        }

        _logBase = logBase;
        return this;
    }

    /// <summary>Sets the Excel number format code (<c>c:numFmt/@formatCode</c>).</summary>
    public ChartAxisOptionsBuilder NumberFormatCode(string formatCode)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formatCode);
        _numberFormatCode = OoxmlXmlSecurity.StripInvalidXmlChars(formatCode);
        return this;
    }

    /// <summary>Enables or disables date-axis emission (<c>c:dateAx</c>) for category axes.</summary>
    public ChartAxisOptionsBuilder UseDateAxis(bool enabled = true, string? dateFormatCode = null)
    {
        _useDateAxis = enabled;
        if (!string.IsNullOrWhiteSpace(dateFormatCode))
        {
            _numberFormatCode = OoxmlXmlSecurity.StripInvalidXmlChars(dateFormatCode);
        }

        return this;
    }

    /// <summary>Explicitly enables or suppresses major gridlines (<c>c:majorGridlines</c>) on this axis.</summary>
    public ChartAxisOptionsBuilder MajorGridlines(bool enabled = true)
    {
        _hasMajorGridlines = enabled;
        return this;
    }

    internal ChartAxisOptions Build(ChartAxisOptions? existing = null) => new()
    {
        Title = _title ?? existing?.Title,
        AxisMin = _min ?? existing?.AxisMin,
        AxisMax = _max ?? existing?.AxisMax,
        MajorUnit = _majorUnit ?? existing?.MajorUnit,
        LogBase = _logBase ?? existing?.LogBase,
        NumberFormatCode = _numberFormatCode ?? existing?.NumberFormatCode,
        UseDateAxis = _useDateAxis || (existing?.UseDateAxis ?? false),
        HasMajorGridlines = _hasMajorGridlines ?? existing?.HasMajorGridlines
    };
}

/// <summary>
/// Immutable trendline configuration (<c>c:trendline</c>) attached to a chart series.
/// </summary>
public sealed record ChartTrendlineOptions
{
    /// <summary>Gets the trendline regression type (default <see cref="ChartTrendlineType.Linear"/>).</summary>
    public ChartTrendlineType Type { get; init; } = ChartTrendlineType.Linear;

    /// <summary>Gets an optional custom display name for the trendline (<c>c:name</c>).</summary>
    public string? Name { get; init; }

    /// <summary>Gets the polynomial order (<c>2..6</c>) used when <see cref="Type"/> is <see cref="ChartTrendlineType.Polynomial"/>.</summary>
    public int Order { get; init; } = 2;

    /// <summary>Gets the moving-average window period (&gt;= 2) used when <see cref="Type"/> is <see cref="ChartTrendlineType.MovingAverage"/>.</summary>
    public int Period { get; init; } = 2;

    /// <summary>Gets the optional forward forecast periods (<c>c:forward</c>).</summary>
    public double? Forward { get; init; }

    /// <summary>Gets the optional backward forecast periods (<c>c:backward</c>).</summary>
    public double? Backward { get; init; }

    /// <summary>Gets the optional fixed Y-intercept (<c>c:intercept</c>).</summary>
    public double? Intercept { get; init; }

    /// <summary>Gets a value indicating whether to display the R-squared value on the chart (<c>c:dispRSqr</c>).</summary>
    public bool DisplayRSquared { get; init; }

    /// <summary>Gets a value indicating whether to display the regression equation on the chart (<c>c:dispEq</c>).</summary>
    public bool DisplayEquation { get; init; }

    /// <summary>Gets an optional 6-digit RGB hex stroke color override for the trendline.</summary>
    public string? ColorHex { get; init; }
}

/// <summary>
/// Immutable error bars configuration (<c>c:errBars</c>) attached to a chart series.
/// </summary>
public sealed record ChartErrorBarsOptions
{
    /// <summary>Gets the calculation mode (<c>fixedVal</c>, <c>percentage</c>, <c>stdDev</c>, <c>stdErr</c>, <c>cust</c>).</summary>
    public ChartErrorBarValueType ValueType { get; init; } = ChartErrorBarValueType.FixedValue;

    /// <summary>Gets the bar direction relative to the point (<c>both</c>, <c>plus</c>, <c>minus</c>).</summary>
    public ChartErrorBarType BarType { get; init; } = ChartErrorBarType.Both;

    /// <summary>Gets an optional explicit axis orientation (<c>x</c> or <c>y</c>) for scatter/bubble error bars.</summary>
    public ChartErrorBarDirection? Direction { get; init; }

    /// <summary>Gets the numeric magnitude for <c>fixedVal</c>, <c>percentage</c>, or <c>stdDev</c> (default <c>1.0</c>).</summary>
    public double Value { get; init; } = 1.0;

    /// <summary>Gets a value indicating whether to suppress end caps (<c>c:noEndCap</c>).</summary>
    public bool NoEndCap { get; init; }

    /// <summary>Gets optional custom positive error values when <see cref="ValueType"/> is <see cref="ChartErrorBarValueType.Custom"/>.</summary>
    public IReadOnlyList<double>? CustomPlusValues { get; init; }

    /// <summary>Gets optional custom negative error values when <see cref="ValueType"/> is <see cref="ChartErrorBarValueType.Custom"/>.</summary>
    public IReadOnlyList<double>? CustomMinusValues { get; init; }
}

/// <summary>
/// Fluent builder for configuring per-series options (color, formula references, scatter X, bubble sizes, trendline, error bars).
/// </summary>
public sealed class ChartSeriesOptionsBuilder
{
    internal string? ColorHexValue { get; private set; }
    internal string? ValuesFormulaRefValue { get; private set; }
    internal string? NameFormulaRefValue { get; private set; }
    internal IReadOnlyList<double>? XValuesData { get; private set; }
    internal string? XValuesFormulaRefValue { get; private set; }
    internal IReadOnlyList<double>? BubbleSizesData { get; private set; }
    internal string? BubbleSizesFormulaRefValue { get; private set; }
    internal ChartTrendlineOptions? TrendlineValue { get; private set; }
    internal ChartErrorBarsOptions? ErrorBarsValue { get; private set; }
    internal bool? SmoothValue { get; private set; }
    internal uint? ExplosionValue { get; private set; }

    /// <summary>Sets an explicit RGB hex color for this series.</summary>
    public ChartSeriesOptionsBuilder Color(string hexColor)
    {
        ColorHexValue = DocumentColor.NormalizeHex(hexColor);
        return this;
    }

    /// <summary>Sets the Excel range formula reference for the series values.</summary>
    public ChartSeriesOptionsBuilder ValuesFormula(string formulaRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formulaRef);
        ValuesFormulaRefValue = ChartBuilder.NormalizeFormulaRef(formulaRef);
        return this;
    }

    /// <summary>Sets the Excel cell formula reference for the series name.</summary>
    public ChartSeriesOptionsBuilder NameFormula(string formulaRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formulaRef);
        NameFormulaRefValue = ChartBuilder.NormalizeFormulaRef(formulaRef);
        return this;
    }

    /// <summary>Sets numeric X coordinates for scatter or bubble charts.</summary>
    public ChartSeriesOptionsBuilder XValues(IEnumerable<double> xValues, string? formulaRef = null)
    {
        ArgumentNullException.ThrowIfNull(xValues);
        XValuesData = ChartBuilder.MaterializeFiniteValues(xValues, nameof(xValues));
        XValuesFormulaRefValue = ChartBuilder.NormalizeFormulaRef(formulaRef);
        return this;
    }

    /// <summary>Sets bubble size values for bubble charts.</summary>
    public ChartSeriesOptionsBuilder BubbleSizes(IEnumerable<double> sizes, string? formulaRef = null)
    {
        ArgumentNullException.ThrowIfNull(sizes);
        BubbleSizesData = ChartBuilder.MaterializeFiniteValues(sizes, nameof(sizes));
        BubbleSizesFormulaRefValue = ChartBuilder.NormalizeFormulaRef(formulaRef);
        return this;
    }

    /// <summary>Attaches a trendline (<c>c:trendline</c>) to this series.</summary>
    public ChartSeriesOptionsBuilder WithTrendline(ChartTrendlineOptions trendline)
    {
        ArgumentNullException.ThrowIfNull(trendline);
        ValidateTrendline(trendline);
        TrendlineValue = trendline;
        return this;
    }

    /// <summary>Attaches a trendline (<c>c:trendline</c>) with common parameters.</summary>
    public ChartSeriesOptionsBuilder WithTrendline(
        ChartTrendlineType type,
        string? name = null,
        int order = 2,
        int period = 2,
        bool displayEquation = false,
        bool displayRSquared = false,
        string? colorHex = null)
    {
        var opts = new ChartTrendlineOptions
        {
            Type = type,
            Name = string.IsNullOrWhiteSpace(name) ? null : OoxmlXmlSecurity.StripInvalidXmlChars(name),
            Order = order,
            Period = period,
            DisplayEquation = displayEquation,
            DisplayRSquared = displayRSquared,
            ColorHex = string.IsNullOrWhiteSpace(colorHex) ? null : DocumentColor.NormalizeHex(colorHex)
        };
        return WithTrendline(opts);
    }

    /// <summary>Attaches error bars (<c>c:errBars</c>) to this series.</summary>
    public ChartSeriesOptionsBuilder WithErrorBars(ChartErrorBarsOptions errorBars)
    {
        ArgumentNullException.ThrowIfNull(errorBars);
        ValidateErrorBars(errorBars);
        ErrorBarsValue = errorBars;
        return this;
    }

    /// <summary>Attaches error bars (<c>c:errBars</c>) with common parameters.</summary>
    public ChartSeriesOptionsBuilder WithErrorBars(
        ChartErrorBarValueType valueType,
        double value = 1.0,
        ChartErrorBarType barType = ChartErrorBarType.Both,
        ChartErrorBarDirection? direction = null,
        bool noEndCap = false) =>
        WithErrorBars(new ChartErrorBarsOptions
        {
            ValueType = valueType,
            Value = value,
            BarType = barType,
            Direction = direction,
            NoEndCap = noEndCap
        });

    /// <summary>Sets whether curve smoothing (<c>c:smooth</c>) is enabled on line or scatter series.</summary>
    public ChartSeriesOptionsBuilder Smooth(bool enabled = true)
    {
        SmoothValue = enabled;
        return this;
    }

    /// <summary>Sets the slice explosion percentage (<c>c:explosion</c>) on pie, doughnut, or of-pie series.</summary>
    public ChartSeriesOptionsBuilder Explosion(uint percent)
    {
        ExplosionValue = percent;
        return this;
    }

    internal static void ValidateTrendline(ChartTrendlineOptions trendline)
    {
        if (!Enum.IsDefined(trendline.Type))
        {
            throw new ArgumentOutOfRangeException(nameof(trendline), trendline.Type, "Unsupported trendline type.");
        }

        if (trendline.Type == ChartTrendlineType.Polynomial && trendline.Order is < 2 or > 6)
        {
            throw new ArgumentOutOfRangeException(nameof(trendline), trendline.Order, "Polynomial trendline order must be between 2 and 6.");
        }

        if (trendline.Type == ChartTrendlineType.MovingAverage && trendline.Period is < 2 or > 255)
        {
            throw new ArgumentOutOfRangeException(nameof(trendline), trendline.Period, "Moving average period must be between 2 and 255.");
        }

        if (trendline.Forward.HasValue && (!double.IsFinite(trendline.Forward.Value) || trendline.Forward.Value < 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(trendline), trendline.Forward, "Trendline forward forecast must be a non-negative finite number.");
        }

        if (trendline.Backward.HasValue && (!double.IsFinite(trendline.Backward.Value) || trendline.Backward.Value < 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(trendline), trendline.Backward, "Trendline backward forecast must be a non-negative finite number.");
        }

        if (trendline.Intercept.HasValue && !double.IsFinite(trendline.Intercept.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(trendline), trendline.Intercept, "Trendline intercept must be a finite number.");
        }
    }

    internal static void ValidateErrorBars(ChartErrorBarsOptions errorBars)
    {
        if (!Enum.IsDefined(errorBars.ValueType))
        {
            throw new ArgumentOutOfRangeException(nameof(errorBars), errorBars.ValueType, "Unsupported error bar value type.");
        }

        if (!Enum.IsDefined(errorBars.BarType))
        {
            throw new ArgumentOutOfRangeException(nameof(errorBars), errorBars.BarType, "Unsupported error bar type.");
        }

        if (errorBars.Direction.HasValue && !Enum.IsDefined(errorBars.Direction.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(errorBars), errorBars.Direction.Value, "Unsupported error bar direction.");
        }

        if (errorBars.ValueType is ChartErrorBarValueType.FixedValue or ChartErrorBarValueType.Percentage or ChartErrorBarValueType.StandardDeviation &&
            (!double.IsFinite(errorBars.Value) || errorBars.Value < 0.0))
        {
            throw new ArgumentOutOfRangeException(nameof(errorBars), errorBars.Value, "Error bar value must be a non-negative finite number.");
        }
    }
}

/// <summary>
/// Immutable snapshot model representing a complete DrawingML chart configuration,
/// usable with <c>ChartEmbeddedWorkbookBuilder</c> and <c>ChartXmlWriter</c>.
/// </summary>
public sealed class OoxmlChartModel
{
    /// <summary>Gets the primary chart type.</summary>
    public ChartType ChartType { get; init; } = ChartType.Column;

    /// <summary>Gets the secondary plot chart type for combo charts (default <see cref="ChartType.Line"/>).</summary>
    public ChartType SecondaryChartType { get; init; } = ChartType.Line;

    /// <summary>Gets the optional chart title.</summary>
    public string? Title { get; init; }

    /// <summary>Gets the category axis labels.</summary>
    public IReadOnlyList<string> Categories { get; init; } = Array.Empty<string>();

    /// <summary>Gets the optional Excel range formula reference for categories.</summary>
    public string? CategoryFormulaRef { get; init; }

    /// <summary>Gets the primary plot series.</summary>
    public IReadOnlyList<ChartSeriesModel> Series { get; init; } = Array.Empty<ChartSeriesModel>();

    /// <summary>Gets the secondary-axis plot series for combo charts.</summary>
    public IReadOnlyList<ChartSeriesModel> SecondarySeries { get; init; } = Array.Empty<ChartSeriesModel>();

    /// <summary>Gets the legend placement.</summary>
    public ChartLegendPosition LegendPosition { get; init; } = ChartLegendPosition.Bottom;

    /// <summary>Gets the primary category / X axis configuration.</summary>
    public ChartAxisOptions CategoryAxis { get; init; } = new();

    /// <summary>Gets the primary value / Y axis configuration.</summary>
    public ChartAxisOptions ValueAxis { get; init; } = new();

    /// <summary>Gets the secondary right-hand value axis configuration.</summary>
    public ChartAxisOptions SecondaryValueAxis { get; init; } = new();

    /// <summary>Gets a value indicating whether data labels are displayed.</summary>
    public bool ShowDataLabels { get; init; }

    /// <summary>Gets a value indicating whether percentage labels are displayed.</summary>
    public bool DataLabelsShowPercent { get; init; }

    /// <summary>Gets the doughnut hole size percentage (<c>10..90</c>).</summary>
    public int HoleSizePercent { get; init; } = 50;

    /// <summary>Gets the scatter rendering style.</summary>
    public ChartScatterStyle ScatterStyle { get; init; } = ChartScatterStyle.LineMarker;

    /// <summary>Gets the radar rendering style.</summary>
    public ChartRadarStyle RadarStyle { get; init; } = ChartRadarStyle.Marker;

    /// <summary>Gets the bubble scale percentage (<c>0..300</c>).</summary>
    public int BubbleScalePercent { get; init; } = 100;

    /// <summary>Gets the normalized 6-digit RGB hex color palette.</summary>
    public IReadOnlyList<string> PaletteColors { get; init; } = ChartBuilder.DefaultPaletteColors;

    /// <summary>Gets the optional relationship ID linking an embedded <c>.xlsx</c> workbook (<c>c:externalData/@r:id</c>).</summary>
    public string? EmbeddedWorkbookRelId { get; init; }

    /// <summary>Gets a value indicating whether <c>c:externalData/c:autoUpdate</c> is enabled (default <see langword="false"/>).</summary>
    public bool EmbeddedWorkbookAutoUpdate { get; init; }

    /// <summary>Gets or sets a value indicating whether the legend overlays the plot area (<c>c:legend/c:overlay</c>).</summary>
    public bool LegendOverlay { get; set; }

    /// <summary>Gets or sets a value indicating whether category names are shown in data labels (<c>c:dLbls/c:showCatName</c>).</summary>
    public bool DataLabelsShowCategory { get; set; }

    /// <summary>Gets or sets optional 3D perspective and rotation angles (<c>c:view3D</c>).</summary>
    public Chart3DViewOptions? View3D { get; set; }

    /// <summary>Gets or sets the optional PivotTable source name for PivotCharts (<c>c:pivotSource/c:name</c>).</summary>
    public string? PivotSourceName { get; set; }

    /// <summary>Gets or sets the PivotTable source format identifier (<c>c:pivotSource/c:fmtId</c>, default <c>0</c>).</summary>
    public uint PivotSourceFormatId { get; set; }

    /// <summary>Gets or sets a value indicating whether companion <c>ChartStylePart</c> and <c>ChartColorStylePart</c> parts should be emitted.</summary>
    public bool IncludeStyleParts { get; set; }

    /// <summary>Gets or sets the optional split position threshold (<c>c:ofPieChart/c:splitPos</c>) for Pie-of-Pie and Bar-of-Pie charts.</summary>
    public double? OfPieSplitPosition { get; set; }

    /// <summary>Gets or sets the DrawingML user shapes overlaid on the chart via <c>ChartDrawingPart</c>.</summary>
    public List<ChartUserShapeModel> UserShapes { get; set; } = [];

    /// <summary>Gets or sets the relationship ID linking the <c>ChartDrawingPart</c> (<c>c:userShapes/@r:id</c>).</summary>
    public string? UserShapesRelId { get; set; }
}

/// <summary>
/// Configures 3D perspective, elevation, and rotation angles (<c>c:view3D</c>) for 3D and surface DrawingML charts.
/// </summary>
public sealed class Chart3DViewOptions
{
    /// <summary>Gets or sets the X-axis elevation angle in degrees (<c>-90..90</c>, default <c>15</c>).</summary>
    public int RotX { get; set; } = 15;

    /// <summary>Gets or sets the Y-axis rotation angle in degrees (<c>0..360</c>, default <c>20</c>).</summary>
    public int RotY { get; set; } = 20;

    /// <summary>Gets or sets the 3D perspective field-of-view angle (<c>0..240</c>, default <c>30</c>).</summary>
    public int Perspective { get; set; } = 30;

    /// <summary>Gets or sets a value indicating whether chart axes are rendered at right angles (<c>c:rAngAx</c>, default <see langword="true"/>).</summary>
    public bool RightAngleAxes { get; set; } = true;
}

/// <summary>
/// Represents a DrawingML user shape (<c>cdr:relSizeAnchor</c> / <c>cdr:sp</c>) attached to a chart via <c>ChartDrawingPart</c>.
/// </summary>
public sealed class ChartUserShapeModel
{
    /// <summary>Gets or sets the relative starting X coordinate (<c>0.0..1.0</c>) within the chart canvas.</summary>
    public double FromX { get; set; }

    /// <summary>Gets or sets the relative starting Y coordinate (<c>0.0..1.0</c>) within the chart canvas.</summary>
    public double FromY { get; set; }

    /// <summary>Gets or sets the relative ending X coordinate (<c>0.0..1.0</c>) within the chart canvas.</summary>
    public double ToX { get; set; }

    /// <summary>Gets or sets the relative ending Y coordinate (<c>0.0..1.0</c>) within the chart canvas.</summary>
    public double ToY { get; set; }

    /// <summary>Gets or sets the display text rendered inside the shape.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets an optional 6-digit RGB hex fill color (with or without leading <c>#</c>).</summary>
    public string? FillHex { get; set; }

    /// <summary>Gets or sets an optional 6-digit RGB hex outline color (with or without leading <c>#</c>).</summary>
    public string? StrokeHex { get; set; }
}
