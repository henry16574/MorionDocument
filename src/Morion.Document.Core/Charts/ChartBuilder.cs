using System;
using System.Collections.Generic;
using Morion.Document.Styling;

namespace Morion.Document.Charts;

/// <summary>
/// Immutable data series definition for a DrawingML chart.
/// </summary>
public sealed record ChartSeriesModel(
    string Name,
    IReadOnlyList<double> Values,
    string? ColorHex = null,
    string? ValuesFormulaRef = null,
    string? NameFormulaRef = null)
{
    /// <summary>Gets optional numeric X values for scatter and bubble charts.</summary>
    public IReadOnlyList<double>? XValues { get; init; }

    /// <summary>Gets optional Excel range formula reference for X values.</summary>
    public string? XValuesFormulaRef { get; init; }

    /// <summary>Gets optional bubble size values for bubble charts.</summary>
    public IReadOnlyList<double>? BubbleSizes { get; init; }

    /// <summary>Gets optional Excel range formula reference for bubble sizes.</summary>
    public string? BubbleSizesFormulaRef { get; init; }

    /// <summary>Gets optional trendline configuration (<c>c:trendline</c>).</summary>
    public ChartTrendlineOptions? Trendline { get; init; }

    /// <summary>Gets optional error bars configuration (<c>c:errBars</c>).</summary>
    public ChartErrorBarsOptions? ErrorBars { get; init; }

    /// <summary>Gets an optional flag indicating whether curve smoothing (<c>c:smooth</c>) is enabled for this series.</summary>
    public bool? Smooth { get; init; }

    /// <summary>Gets an optional slice explosion percentage (<c>c:explosion</c>) for pie, doughnut, or of-pie series.</summary>
    public uint? Explosion { get; init; }
}

/// <summary>
/// Fluent builder for native DrawingML charts (<c>c:chartSpace</c>).
/// </summary>
public sealed class ChartBuilder
{
    internal static readonly string[] DefaultPaletteColors =
    [
        "0F6CBD",
        "038387",
        "107C10",
        "F7630C",
        "8764B8",
        "D13438",
        "0078D4",
        "4F6BED"
    ];

    private readonly List<string> _categories = [];
    private readonly List<ChartSeriesModel> _series = [];
    private readonly List<ChartSeriesModel> _secondarySeries = [];
    private readonly List<string> _palette = [.. DefaultPaletteColors];

    internal ChartType ChartKind { get; private set; } = ChartType.Column;
    internal ChartType SecondaryChartKind { get; private set; } = ChartType.Line;
    internal string? ChartTitle { get; private set; }
    internal string? CategoryFormulaRef { get; private set; }
    internal ChartLegendPosition LegendPosition { get; private set; } = ChartLegendPosition.Bottom;
    internal string? CategoryAxisTitleText { get; private set; }
    internal string? ValueAxisTitleText { get; private set; }
    internal string? SecondaryValueAxisTitleText { get; private set; }
    internal ChartAxisOptions CategoryAxisOptions { get; private set; } = new();
    internal ChartAxisOptions ValueAxisOptions { get; private set; } = new();
    internal ChartAxisOptions SecondaryValueAxisOptions { get; private set; } = new();
    internal bool DataLabelsVisible { get; private set; }
    internal bool DataLabelsShowPercent { get; private set; }
    internal int HoleSizePercentValue { get; private set; } = 50;
    internal ChartScatterStyle ScatterStyleValue { get; private set; } = ChartScatterStyle.LineMarker;
    internal ChartRadarStyle RadarStyleValue { get; private set; } = ChartRadarStyle.Marker;
    internal int BubbleScalePercentValue { get; private set; } = 100;
    internal string? EmbeddedWorkbookRelIdValue { get; private set; }
    internal bool EmbeddedWorkbookAutoUpdateValue { get; private set; }
    internal bool HasExplicitPalette { get; private set; }

    /// <summary>Gets or sets a value indicating whether the chart legend overlays the plot area (<c>c:legend/c:overlay</c>).</summary>
    public bool LegendOverlay { get; set; }

    /// <summary>Gets or sets a value indicating whether category names are shown in data labels (<c>c:dLbls/c:showCatName</c>).</summary>
    public bool DataLabelsShowCategory { get; set; }

    /// <summary>Gets or sets optional 3D perspective and rotation angles (<c>c:view3D</c>).</summary>
    public Chart3DViewOptions? View3D { get; set; }

    /// <summary>Gets or sets the optional PivotTable source name for PivotCharts (<c>c:pivotSource/c:name</c>).</summary>
    public string? PivotSourceName { get; set; }

    /// <summary>Gets or sets the PivotTable source format identifier (<c>c:pivotSource/c:fmtId</c>, default <c>0</c>).</summary>
    public uint PivotSourceFormatId { get; set; }

    /// <summary>Gets or sets a value indicating whether default Office 2013+ <c>ChartStylePart</c> and <c>ChartColorStylePart</c> parts should be generated.</summary>
    public bool IncludeStyleParts { get; set; }

    /// <summary>Gets or sets the optional split position threshold (<c>c:ofPieChart/c:splitPos</c>) for Pie-of-Pie and Bar-of-Pie charts.</summary>
    public double? OfPieSplitPosition { get; set; }

    /// <summary>Gets the mutable list of DrawingML user shapes overlaid on the chart via <c>ChartDrawingPart</c>.</summary>
    public List<ChartUserShapeModel> UserShapes { get; } = [];

    /// <summary>Gets or sets the relationship ID linking the <c>ChartDrawingPart</c> (<c>c:userShapes/@r:id</c>).</summary>
    public string? UserShapesRelId { get; set; }

    internal IReadOnlyList<string> CategoryItems => _categories;
    internal IReadOnlyList<ChartSeriesModel> SeriesItems => _series;
    internal IReadOnlyList<ChartSeriesModel> SecondarySeriesItems => _secondarySeries;
    internal IReadOnlyList<string> PaletteColors => _palette;

    /// <summary>
    /// Sets the chart type (default <see cref="ChartType.Column"/>).
    /// </summary>
    public ChartBuilder Type(ChartType kind)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported chart type.");
        }

        ChartKind = kind;
        return this;
    }

    /// <summary>
    /// Sets the chart type used for secondary-axis series in combo charts (default <see cref="ChartType.Line"/>).
    /// </summary>
    public ChartBuilder SecondaryType(ChartType kind)
    {
        if (kind is not (ChartType.Line or ChartType.Column or ChartType.StackedColumn or ChartType.StackedColumn100 or ChartType.Area))
        {
            throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "Secondary combo chart type must be Line, Column, StackedColumn, StackedColumn100, or Area.");
        }

        SecondaryChartKind = kind;
        return this;
    }

    /// <summary>
    /// Sets the chart title.
    /// </summary>
    public ChartBuilder Title(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        ChartTitle = OoxmlXmlSecurity.StripInvalidXmlChars(title);
        return this;
    }

    /// <summary>
    /// Sets the category axis labels.
    /// </summary>
    public ChartBuilder Categories(params string[] categories)
    {
        ArgumentNullException.ThrowIfNull(categories);
        return Categories((IEnumerable<string>)categories);
    }

    /// <summary>
    /// Sets the category axis labels from a sequence.
    /// </summary>
    public ChartBuilder Categories(IEnumerable<string> categories)
    {
        ArgumentNullException.ThrowIfNull(categories);
        _categories.Clear();
        foreach (string item in categories)
        {
            _categories.Add(OoxmlXmlSecurity.StripInvalidXmlChars(item ?? string.Empty));
        }

        return this;
    }

    /// <summary>
    /// Sets an Excel range formula reference for the categories (e.g., <c>'Sales'!$A$2:$A$5</c>).
    /// </summary>
    public ChartBuilder CategoryFormula(string formulaRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formulaRef);
        CategoryFormulaRef = NormalizeFormulaRef(formulaRef);
        return this;
    }

    /// <summary>
    /// Adds a numeric data series to the primary plot.
    /// </summary>
    public ChartBuilder AddSeries(
        string name,
        IEnumerable<double> values,
        string? colorHex = null,
        string? valuesFormulaRef = null,
        string? nameFormulaRef = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(values);

        List<double> materialized = MaterializeFiniteValues(values, nameof(values));
        string cleanName = OoxmlXmlSecurity.StripInvalidXmlChars(name);
        string? normalizedColor = string.IsNullOrWhiteSpace(colorHex)
            ? null
            : DocumentColor.NormalizeHex(colorHex);

        _series.Add(new ChartSeriesModel(
            cleanName,
            materialized,
            normalizedColor,
            NormalizeFormulaRef(valuesFormulaRef),
            NormalizeFormulaRef(nameFormulaRef)));

        return this;
    }

    /// <summary>
    /// Adds a numeric data series to the primary plot with trendline, error bar, or XY/bubble options.
    /// </summary>
    public ChartBuilder AddSeries(
        string name,
        IEnumerable<double> values,
        Action<ChartSeriesOptionsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(configure);

        var opts = new ChartSeriesOptionsBuilder();
        configure(opts);

        _series.Add(BuildSeriesFromOptions(name, values, opts));
        return this;
    }

    /// <summary>
    /// Adds a numeric data series plotted against the secondary right-hand value axis (<c>axPos="r"</c>).
    /// </summary>
    public ChartBuilder AddSecondarySeries(
        string name,
        IEnumerable<double> values,
        string? colorHex = null,
        string? valuesFormulaRef = null,
        string? nameFormulaRef = null,
        Action<ChartSeriesOptionsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(values);

        var opts = new ChartSeriesOptionsBuilder();
        if (!string.IsNullOrWhiteSpace(colorHex))
        {
            opts.Color(colorHex);
        }

        if (!string.IsNullOrWhiteSpace(valuesFormulaRef))
        {
            opts.ValuesFormula(valuesFormulaRef);
        }

        if (!string.IsNullOrWhiteSpace(nameFormulaRef))
        {
            opts.NameFormula(nameFormulaRef);
        }

        configure?.Invoke(opts);
        _secondarySeries.Add(BuildSeriesFromOptions(name, values, opts));
        return this;
    }

    /// <summary>
    /// Adds an XY scatter series with explicit numeric X and Y coordinates.
    /// </summary>
    public ChartBuilder AddScatterSeries(
        string name,
        IEnumerable<double> xValues,
        IEnumerable<double> yValues,
        string? colorHex = null,
        Action<ChartSeriesOptionsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(xValues);
        ArgumentNullException.ThrowIfNull(yValues);

        var opts = new ChartSeriesOptionsBuilder();
        opts.XValues(xValues);
        if (!string.IsNullOrWhiteSpace(colorHex))
        {
            opts.Color(colorHex);
        }

        configure?.Invoke(opts);
        _series.Add(BuildSeriesFromOptions(name, yValues, opts));
        return this;
    }

    /// <summary>
    /// Adds a bubble chart series with explicit X, Y, and bubble size values.
    /// </summary>
    public ChartBuilder AddBubbleSeries(
        string name,
        IEnumerable<double> xValues,
        IEnumerable<double> yValues,
        IEnumerable<double> bubbleSizes,
        string? colorHex = null,
        Action<ChartSeriesOptionsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(xValues);
        ArgumentNullException.ThrowIfNull(yValues);
        ArgumentNullException.ThrowIfNull(bubbleSizes);

        var opts = new ChartSeriesOptionsBuilder();
        opts.XValues(xValues).BubbleSizes(bubbleSizes);
        if (!string.IsNullOrWhiteSpace(colorHex))
        {
            opts.Color(colorHex);
        }

        configure?.Invoke(opts);
        _series.Add(BuildSeriesFromOptions(name, yValues, opts));
        return this;
    }

    /// <summary>
    /// Configures a High-Low-Close (3 series) or Open-High-Low-Close (4 series) stock chart series set.
    /// </summary>
    public ChartBuilder AddStockSeries(
        IEnumerable<double> high,
        IEnumerable<double> low,
        IEnumerable<double> close,
        IEnumerable<double>? open = null)
    {
        ArgumentNullException.ThrowIfNull(high);
        ArgumentNullException.ThrowIfNull(low);
        ArgumentNullException.ThrowIfNull(close);

        if (open is not null)
        {
            AddSeries("Open", open);
        }

        AddSeries("High", high);
        AddSeries("Low", low);
        AddSeries("Close", close);
        return this;
    }

    /// <summary>
    /// Sets the legend placement (default <see cref="ChartLegendPosition.Bottom"/>).
    /// </summary>
    public ChartBuilder Legend(ChartLegendPosition pos)
    {
        if (!Enum.IsDefined(pos))
        {
            throw new ArgumentOutOfRangeException(nameof(pos), pos, "Unsupported legend position.");
        }

        LegendPosition = pos;
        return this;
    }

    /// <summary>
    /// Sets the legend placement and whether the legend overlays the plot area (<c>c:legend/c:overlay</c>).
    /// </summary>
    public ChartBuilder Legend(ChartLegendPosition pos, bool overlay)
    {
        Legend(pos);
        LegendOverlay = overlay;
        return this;
    }

    /// <summary>
    /// Sets the category axis title.
    /// </summary>
    public ChartBuilder CategoryAxisTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(title);
        CategoryAxisTitleText = clean;
        CategoryAxisOptions = CategoryAxisOptions with { Title = clean };
        return this;
    }

    /// <summary>
    /// Sets the primary value axis title.
    /// </summary>
    public ChartBuilder ValueAxisTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(title);
        ValueAxisTitleText = clean;
        ValueAxisOptions = ValueAxisOptions with { Title = clean };
        return this;
    }

    /// <summary>
    /// Sets the secondary right-hand value axis title.
    /// </summary>
    public ChartBuilder SecondaryValueAxisTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(title);
        SecondaryValueAxisTitleText = clean;
        SecondaryValueAxisOptions = SecondaryValueAxisOptions with { Title = clean };
        return this;
    }

    /// <summary>
    /// Configures primary category / X axis options (min, max, major unit, log base, number format, date axis).
    /// </summary>
    public ChartBuilder CategoryAxis(Action<ChartAxisOptionsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new ChartAxisOptionsBuilder();
        configure(builder);
        CategoryAxisOptions = builder.Build(CategoryAxisOptions);
        if (CategoryAxisOptions.Title is not null)
        {
            CategoryAxisTitleText = CategoryAxisOptions.Title;
        }

        return this;
    }

    /// <summary>
    /// Configures primary value / Y axis options (min, max, major unit, log base, number format).
    /// </summary>
    public ChartBuilder ValueAxis(Action<ChartAxisOptionsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new ChartAxisOptionsBuilder();
        configure(builder);
        ValueAxisOptions = builder.Build(ValueAxisOptions);
        if (ValueAxisOptions.Title is not null)
        {
            ValueAxisTitleText = ValueAxisOptions.Title;
        }

        return this;
    }

    /// <summary>
    /// Configures secondary right-hand value axis options (min, max, major unit, log base, number format).
    /// </summary>
    public ChartBuilder SecondaryValueAxis(Action<ChartAxisOptionsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = new ChartAxisOptionsBuilder();
        configure(builder);
        SecondaryValueAxisOptions = builder.Build(SecondaryValueAxisOptions);
        if (SecondaryValueAxisOptions.Title is not null)
        {
            SecondaryValueAxisTitleText = SecondaryValueAxisOptions.Title;
        }

        return this;
    }

    /// <summary>Sets the primary value axis minimum bound (<c>c:scaling/c:min</c>).</summary>
    public ChartBuilder AxisMin(double min) => ValueAxis(a => a.Min(min));

    /// <summary>Sets the primary value axis maximum bound (<c>c:scaling/c:max</c>).</summary>
    public ChartBuilder AxisMax(double max) => ValueAxis(a => a.Max(max));

    /// <summary>Sets the primary value axis major unit spacing (<c>c:majorUnit</c>).</summary>
    public ChartBuilder MajorUnit(double unit) => ValueAxis(a => a.MajorUnit(unit));

    /// <summary>Sets the primary value axis logarithmic scale base (<c>2..1000</c>).</summary>
    public ChartBuilder LogBase(double logBase) => ValueAxis(a => a.LogBase(logBase));

    /// <summary>Sets the primary value axis number format code (<c>c:numFmt/@formatCode</c>).</summary>
    public ChartBuilder NumberFormatCode(string formatCode) => ValueAxis(a => a.NumberFormatCode(formatCode));

    /// <summary>Enables date-axis mode (<c>c:dateAx</c>) on the category axis with an optional date format code.</summary>
    public ChartBuilder UseDateAxis(bool useDateAxis = true, string? dateFormatCode = null) =>
        CategoryAxis(a => a.UseDateAxis(useDateAxis, dateFormatCode));

    /// <summary>
    /// Configures visibility of data labels, percentage display, and category name display.
    /// </summary>
    public ChartBuilder ShowDataLabels(bool show = true, bool showPercent = false, bool showCategory = false)
    {
        DataLabelsVisible = show;
        DataLabelsShowPercent = show && showPercent;
        DataLabelsShowCategory = show && showCategory;
        return this;
    }

    /// <summary>
    /// Sets the doughnut center hole size percentage, clamped to <c>10..90</c> (default <c>50</c>).
    /// </summary>
    public ChartBuilder HoleSizePercent(int percent)
    {
        HoleSizePercentValue = Math.Clamp(percent, 10, 90);
        return this;
    }

    /// <summary>
    /// Sets the scatter chart rendering style (default <see cref="ChartScatterStyle.LineMarker"/>).
    /// </summary>
    public ChartBuilder ScatterStyle(ChartScatterStyle style)
    {
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style), style, "Unsupported scatter style.");
        }

        ScatterStyleValue = style;
        return this;
    }

    /// <summary>
    /// Sets the radar chart rendering style (default <see cref="ChartRadarStyle.Marker"/>).
    /// </summary>
    public ChartBuilder RadarStyle(ChartRadarStyle style)
    {
        if (!Enum.IsDefined(style))
        {
            throw new ArgumentOutOfRangeException(nameof(style), style, "Unsupported radar style.");
        }

        RadarStyleValue = style;
        return this;
    }

    /// <summary>
    /// Sets the bubble size scale percentage, clamped to <c>0..300</c> (default <c>100</c>).
    /// </summary>
    public ChartBuilder BubbleScale(int scalePercent)
    {
        BubbleScalePercentValue = Math.Clamp(scalePercent, 0, 300);
        return this;
    }

    /// <summary>
    /// Sets the relationship ID linking an embedded <c>.xlsx</c> workbook (<c>c:externalData/@r:id</c>).
    /// </summary>
    public ChartBuilder EmbeddedWorkbookRelId(string relId, bool autoUpdate = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relId);
        EmbeddedWorkbookRelIdValue = OoxmlXmlSecurity.StripInvalidXmlChars(relId).Trim();
        EmbeddedWorkbookAutoUpdateValue = autoUpdate;
        return this;
    }

    /// <summary>
    /// Replaces the default Fluent 2 series/slice color palette.
    /// </summary>
    public ChartBuilder Palette(params string[] hexColors)
    {
        ArgumentNullException.ThrowIfNull(hexColors);
        if (hexColors.Length == 0)
        {
            throw new ArgumentException("Palette must contain at least one hex color.", nameof(hexColors));
        }

        var normalized = new List<string>(hexColors.Length);
        foreach (string hex in hexColors)
        {
            normalized.Add(DocumentColor.NormalizeHex(hex));
        }

        _palette.Clear();
        _palette.AddRange(normalized);
        HasExplicitPalette = true;
        return this;
    }

    /// <summary>
    /// Applies the chart color palette from an <see cref="OoxmlTheme"/>.
    /// </summary>
    public ChartBuilder WithTheme(OoxmlTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return Palette([.. theme.Colors.ChartPalette]);
    }

    /// <summary>
    /// Configures 3D viewing angles and perspective (<c>c:view3D</c>) for 3D and surface charts.
    /// </summary>
    public ChartBuilder With3DView(int rotX = 15, int rotY = 20, int perspective = 30, bool rightAngleAxes = true)
    {
        View3D = new Chart3DViewOptions
        {
            RotX = rotX,
            RotY = rotY,
            Perspective = perspective,
            RightAngleAxes = rightAngleAxes
        };
        return this;
    }

    /// <summary>
    /// Configures 3D viewing angles and perspective (<c>c:view3D</c>) from a <see cref="Chart3DViewOptions"/> instance.
    /// </summary>
    public ChartBuilder With3DView(Chart3DViewOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        View3D = new Chart3DViewOptions
        {
            RotX = options.RotX,
            RotY = options.RotY,
            Perspective = options.Perspective,
            RightAngleAxes = options.RightAngleAxes
        };
        return this;
    }

    /// <summary>
    /// Links this chart to an Excel PivotTable data source (<c>c:pivotSource</c>).
    /// </summary>
    public ChartBuilder WithPivotSource(string name, uint formatId = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        PivotSourceName = OoxmlXmlSecurity.StripInvalidXmlChars(name).Trim();
        PivotSourceFormatId = formatId;
        return this;
    }

    /// <summary>
    /// Enables or disables generation of companion Office 2013+ <c>ChartStylePart</c> and <c>ChartColorStylePart</c> parts.
    /// </summary>
    public ChartBuilder WithDefaultStyleParts(bool enabled = true)
    {
        IncludeStyleParts = enabled;
        return this;
    }

    /// <summary>
    /// Adds a DrawingML user shape overlay (<c>cdr:relSizeAnchor</c> / <c>cdr:sp</c>) for <c>ChartDrawingPart</c>.
    /// </summary>
    public ChartBuilder AddUserShape(ChartUserShapeModel shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        UserShapes.Add(shape);
        return this;
    }

    /// <summary>
    /// Sets the split position threshold (<c>c:ofPieChart/c:splitPos</c>) for Pie-of-Pie and Bar-of-Pie charts.
    /// </summary>
    public ChartBuilder WithOfPieSplitPosition(double splitPosition)
    {
        if (!double.IsFinite(splitPosition) || splitPosition <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(splitPosition), splitPosition, "Of-pie split position must be a finite number greater than 0.");
        }

        OfPieSplitPosition = splitPosition;
        return this;
    }

    /// <summary>
    /// Sets the relationship ID linking the companion <c>ChartDrawingPart</c> (<c>c:userShapes/@r:id</c>).
    /// </summary>
    public ChartBuilder WithUserShapesRelId(string relId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relId);
        UserShapesRelId = OoxmlXmlSecurity.StripInvalidXmlChars(relId).Trim();
        return this;
    }

    /// <summary>
    /// Produces an immutable <see cref="OoxmlChartModel"/> snapshot of this builder's configuration.
    /// </summary>
    public OoxmlChartModel ToModel() => new()
    {
        ChartType = ChartKind,
        SecondaryChartType = SecondaryChartKind,
        Title = ChartTitle,
        Categories = [.. _categories],
        CategoryFormulaRef = CategoryFormulaRef,
        Series = [.. _series],
        SecondarySeries = [.. _secondarySeries],
        LegendPosition = LegendPosition,
        LegendOverlay = LegendOverlay,
        CategoryAxis = CategoryAxisOptions with { Title = CategoryAxisTitleText ?? CategoryAxisOptions.Title },
        ValueAxis = ValueAxisOptions with { Title = ValueAxisTitleText ?? ValueAxisOptions.Title },
        SecondaryValueAxis = SecondaryValueAxisOptions with { Title = SecondaryValueAxisTitleText ?? SecondaryValueAxisOptions.Title },
        ShowDataLabels = DataLabelsVisible,
        DataLabelsShowPercent = DataLabelsShowPercent,
        DataLabelsShowCategory = DataLabelsShowCategory,
        HoleSizePercent = HoleSizePercentValue,
        ScatterStyle = ScatterStyleValue,
        RadarStyle = RadarStyleValue,
        BubbleScalePercent = BubbleScalePercentValue,
        PaletteColors = [.. _palette],
        EmbeddedWorkbookRelId = EmbeddedWorkbookRelIdValue,
        EmbeddedWorkbookAutoUpdate = EmbeddedWorkbookAutoUpdateValue,
        View3D = View3D is null
            ? null
            : new Chart3DViewOptions
            {
                RotX = View3D.RotX,
                RotY = View3D.RotY,
                Perspective = View3D.Perspective,
                RightAngleAxes = View3D.RightAngleAxes
            },
        PivotSourceName = PivotSourceName,
        PivotSourceFormatId = PivotSourceFormatId,
        IncludeStyleParts = IncludeStyleParts,
        OfPieSplitPosition = OfPieSplitPosition,
        UserShapes = [.. UserShapes],
        UserShapesRelId = UserShapesRelId
    };

    private static ChartSeriesModel BuildSeriesFromOptions(
        string name,
        IEnumerable<double> values,
        ChartSeriesOptionsBuilder opts)
    {
        List<double> materialized = MaterializeFiniteValues(values, nameof(values));
        string cleanName = OoxmlXmlSecurity.StripInvalidXmlChars(name);
        return new ChartSeriesModel(
            cleanName,
            materialized,
            opts.ColorHexValue,
            opts.ValuesFormulaRefValue,
            opts.NameFormulaRefValue)
        {
            XValues = opts.XValuesData,
            XValuesFormulaRef = opts.XValuesFormulaRefValue,
            BubbleSizes = opts.BubbleSizesData,
            BubbleSizesFormulaRef = opts.BubbleSizesFormulaRefValue,
            Trendline = opts.TrendlineValue,
            ErrorBars = opts.ErrorBarsValue,
            Smooth = opts.SmoothValue,
            Explosion = opts.ExplosionValue
        };
    }

    internal static List<double> MaterializeFiniteValues(IEnumerable<double> values, string paramName)
    {
        var materialized = new List<double>();
        foreach (double v in values)
        {
            if (!double.IsFinite(v))
            {
                throw new ArgumentOutOfRangeException(paramName, "Chart values must be finite numbers.");
            }

            materialized.Add(v);
        }

        return materialized;
    }

    internal static string? NormalizeFormulaRef(string? formulaRef)
    {
        if (string.IsNullOrWhiteSpace(formulaRef))
        {
            return null;
        }

        string cleaned = OoxmlXmlSecurity.StripInvalidXmlChars(formulaRef).Trim();
        if (cleaned.StartsWith('='))
        {
            cleaned = cleaned.TrimStart('=').Trim();
        }

        return cleaned.Length == 0 ? null : cleaned;
    }
}
