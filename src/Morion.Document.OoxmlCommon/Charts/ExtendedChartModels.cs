using System.Collections.Generic;

namespace Morion.Document.Charts;

/// <summary>
/// Identifies the Office 2016+ DrawingML Extended Chart (<c>cx:*</c>) layout type.
/// </summary>
public enum ExtendedChartType
{
    /// <summary>Waterfall chart displaying running cumulative totals and subtotals.</summary>
    Waterfall,

    /// <summary>Hierarchical Treemap chart displaying proportional nested rectangles.</summary>
    Treemap,

    /// <summary>Hierarchical Sunburst chart displaying concentric radial rings.</summary>
    Sunburst,

    /// <summary>Statistical Histogram chart grouping continuous values into bins.</summary>
    Histogram,

    /// <summary>Statistical Box &amp; Whisker chart displaying quartile distributions and outliers.</summary>
    BoxWhisker,

    /// <summary>Funnel chart displaying progressively decreasing stages in a process.</summary>
    Funnel
}

/// <summary>
/// Represents a single data series within an Office 2016+ Extended Chart (<c>cx:series</c>).
/// </summary>
public sealed class ExtendedChartSeries
{
    /// <summary>Gets or sets the display name of the series.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the category labels aligned with <see cref="Values"/>.</summary>
    public IReadOnlyList<string> Categories { get; set; } = [];

    /// <summary>Gets or sets the numeric values of the series.</summary>
    public IReadOnlyList<double> Values { get; set; } = [];

    /// <summary>
    /// Gets or sets zero-based point indices marked as subtotals/totals in a <see cref="ExtendedChartType.Waterfall"/> chart.
    /// </summary>
    public IReadOnlyList<int>? SubtotalIndices { get; set; }
}

/// <summary>
/// Represents the authoring model for an Office 2016+ DrawingML Extended Chart (<c>cx:chartSpace</c>).
/// </summary>
public sealed class ExtendedChartModel
{
    /// <summary>Gets or sets the extended chart layout type.</summary>
    public ExtendedChartType ChartType { get; set; } = ExtendedChartType.Waterfall;

    /// <summary>Gets or sets the optional chart title displayed above the plot area.</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets a value indicating whether the chart legend is rendered.</summary>
    public bool ShowLegend { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether data labels are displayed on series points.</summary>
    public bool ShowDataLabels { get; set; }

    /// <summary>Gets the mutable collection of series included in the extended chart.</summary>
    public List<ExtendedChartSeries> Series { get; } = [];
}

/// <summary>
/// Represents the structured read result parsed from a DrawingML Extended Chart (<c>cx:chartSpace</c>) XML part.
/// </summary>
/// <param name="ChartType">The detected <see cref="ExtendedChartType"/> of the chart.</param>
/// <param name="Title">The chart title text, or <see langword="null"/> when omitted.</param>
/// <param name="HasLegend"><see langword="true"/> if a <c>cx:legend</c> element is present; otherwise <see langword="false"/>.</param>
/// <param name="Series">The ordered list of parsed extended chart series.</param>
public sealed record ExtendedChartReadData(
    ExtendedChartType ChartType,
    string? Title,
    bool HasLegend,
    IReadOnlyList<ExtendedChartSeries> Series);
