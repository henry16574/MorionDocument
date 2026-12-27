using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Visual chart type for an Excel Sparkline group (<c>x14:sparklineGroup/@type</c>).
/// </summary>
public enum ExcelSparklineType
{
    /// <summary>Line sparkline (default; <c>type</c> omitted or <c>line</c>).</summary>
    Line = 0,

    /// <summary>Column bar sparkline (<c>column</c>).</summary>
    Column = 1,

    /// <summary>Win/Loss sparkline (<c>stacked</c>).</summary>
    WinLoss = 2
}

/// <summary>
/// Controls how empty cells are plotted in an Excel Sparkline (<c>displayEmptyCellsAs</c>).
/// </summary>
public enum ExcelSparklineEmptyCells
{
    /// <summary>Leave gaps for empty cells (<c>gap</c>).</summary>
    Gap = 0,

    /// <summary>Plot empty cells as zero (<c>zero</c>).</summary>
    Zero = 1,

    /// <summary>Connect non-empty points with a line (<c>span</c>).</summary>
    Span = 2
}

/// <summary>
/// Vertical axis scaling mode for an Excel Sparkline group (<c>minAxisType</c> / <c>maxAxisType</c>).
/// </summary>
public enum ExcelSparklineAxisScale
{
    /// <summary>Automatic per-sparkline scaling (<c>individual</c>).</summary>
    Individual = 0,

    /// <summary>Shared automatic scaling across the group (<c>group</c>).</summary>
    Group = 1,

    /// <summary>Explicit manual bound (<c>custom</c>, paired with <c>manualMin</c>/<c>manualMax</c>).</summary>
    Custom = 2
}

/// <summary>
/// Represents a single sparkline mapping a data range formula (<c>xm:f</c>) to a target cell (<c>xm:sqref</c>).
/// </summary>
/// <param name="Formula">Data range reference such as <c>"Sheet1!B2:E2"</c>.</param>
/// <param name="LocationRef">Target cell address such as <c>"F2"</c>.</param>
public readonly record struct ExcelSparklineItem(string Formula, string LocationRef);

/// <summary>
/// Configures an Office 2010+ Sparkline group (<c>x14:sparklineGroup</c>) stored inside worksheet <c>&lt;extLst&gt;</c>.
/// </summary>
public sealed class ExcelSparklineGroupOptions
{
    /// <summary>Gets or sets the sparkline visual type (default: <see cref="ExcelSparklineType.Line"/>).</summary>
    public ExcelSparklineType Type { get; set; } = ExcelSparklineType.Line;

    /// <summary>Gets or sets how empty cells are displayed (default: <see cref="ExcelSparklineEmptyCells.Gap"/>).</summary>
    public ExcelSparklineEmptyCells DisplayEmptyCellsAs { get; set; } = ExcelSparklineEmptyCells.Gap;

    /// <summary>Gets or sets the line weight in points for line sparklines (default: <c>0.75</c>).</summary>
    public double LineWeightPt { get; set; } = 0.75;

    /// <summary>Gets or sets an optional date axis range formula (<c>xm:f</c> on the group; sets <c>dateAxis="1"</c>).</summary>
    public string? DateAxisRange { get; set; }

    /// <summary>Gets or sets whether points are plotted right-to-left (<c>rightToLeft="1"</c>).</summary>
    public bool RightToLeft { get; set; }

    /// <summary>Gets or sets whether the horizontal axis line is displayed (<c>displayXAxis="1"</c>).</summary>
    public bool DisplayXAxis { get; set; }

    /// <summary>Gets or sets whether data in hidden rows and columns is plotted (<c>displayHidden="1"</c>).</summary>
    public bool DisplayHidden { get; set; }

    /// <summary>Gets or sets whether individual data point markers are shown (<c>markers="1"</c>).</summary>
    public bool ShowMarkers { get; set; }

    /// <summary>Gets or sets whether the highest data point is highlighted (<c>high="1"</c>).</summary>
    public bool ShowHigh { get; set; }

    /// <summary>Gets or sets whether the lowest data point is highlighted (<c>low="1"</c>).</summary>
    public bool ShowLow { get; set; }

    /// <summary>Gets or sets whether the first data point is highlighted (<c>first="1"</c>).</summary>
    public bool ShowFirst { get; set; }

    /// <summary>Gets or sets whether the last data point is highlighted (<c>last="1"</c>).</summary>
    public bool ShowLast { get; set; }

    /// <summary>Gets or sets whether negative data points are highlighted (<c>negative="1"</c>).</summary>
    public bool ShowNegative { get; set; }

    /// <summary>Gets or sets the minimum vertical axis scaling mode.</summary>
    public ExcelSparklineAxisScale MinAxisType { get; set; } = ExcelSparklineAxisScale.Individual;

    /// <summary>Gets or sets the maximum vertical axis scaling mode.</summary>
    public ExcelSparklineAxisScale MaxAxisType { get; set; } = ExcelSparklineAxisScale.Individual;

    /// <summary>Gets or sets the explicit manual vertical axis minimum (automatically enables <see cref="ExcelSparklineAxisScale.Custom"/>).</summary>
    public double? ManualMin { get; set; }

    /// <summary>Gets or sets the explicit manual vertical axis maximum (automatically enables <see cref="ExcelSparklineAxisScale.Custom"/>).</summary>
    public double? ManualMax { get; set; }

    /// <summary>Gets or sets the primary series RGB hex color (for example, <c>"376092"</c>).</summary>
    public string? SeriesColorHex { get; set; } = "376092";

    /// <summary>Gets or sets the negative points RGB hex color.</summary>
    public string? NegativeColorHex { get; set; } = "D00000";

    /// <summary>Gets or sets the horizontal axis RGB hex color.</summary>
    public string? AxisColorHex { get; set; } = "000000";

    /// <summary>Gets or sets the markers RGB hex color.</summary>
    public string? MarkersColorHex { get; set; }

    /// <summary>Gets or sets the first point RGB hex color.</summary>
    public string? FirstColorHex { get; set; }

    /// <summary>Gets or sets the last point RGB hex color.</summary>
    public string? LastColorHex { get; set; }

    /// <summary>Gets or sets the highest point RGB hex color.</summary>
    public string? HighColorHex { get; set; }

    /// <summary>Gets or sets the lowest point RGB hex color.</summary>
    public string? LowColorHex { get; set; }

    /// <summary>Gets the sparklines belonging to this group.</summary>
    public List<ExcelSparklineItem> Items { get; } = new();

    /// <summary>Adds a sparkline item mapping <paramref name="dataRangeFormula"/> to <paramref name="locationCellRef"/>.</summary>
    public ExcelSparklineGroupOptions Add(string dataRangeFormula, string locationCellRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRangeFormula);
        ArgumentException.ThrowIfNullOrWhiteSpace(locationCellRef);
        Items.Add(new ExcelSparklineItem(
            SpreadsheetAnalyticsHelper.StripLeadingEquals(dataRangeFormula),
            locationCellRef.Trim().ToUpperInvariant()));
        return this;
    }
}

/// <summary>
/// Read model representing a parsed <c>x14:sparklineGroup</c> from a worksheet.
/// </summary>
public sealed class ExcelSparklineGroupReadInfo
{
    /// <summary>Gets the sparkline visual type.</summary>
    public ExcelSparklineType Type { get; init; }

    /// <summary>Gets how empty cells are displayed.</summary>
    public ExcelSparklineEmptyCells DisplayEmptyCellsAs { get; init; }

    /// <summary>Gets the line weight in points.</summary>
    public double? LineWeightPt { get; init; }

    /// <summary>Gets the optional date axis formula (<c>xm:f</c>).</summary>
    public string? DateAxisRange { get; init; }

    /// <summary>Gets a value indicating whether the sparkline uses a date axis.</summary>
    public bool IsDateAxis { get; init; }

    /// <summary>Gets a value indicating whether the sparkline plots right-to-left.</summary>
    public bool RightToLeft { get; init; }

    /// <summary>Gets a value indicating whether the horizontal axis is displayed.</summary>
    public bool DisplayXAxis { get; init; }

    /// <summary>Gets a value indicating whether hidden cells are plotted.</summary>
    public bool DisplayHidden { get; init; }

    /// <summary>Gets a value indicating whether markers are shown.</summary>
    public bool ShowMarkers { get; init; }

    /// <summary>Gets a value indicating whether the high point is highlighted.</summary>
    public bool ShowHigh { get; init; }

    /// <summary>Gets a value indicating whether the low point is highlighted.</summary>
    public bool ShowLow { get; init; }

    /// <summary>Gets a value indicating whether the first point is highlighted.</summary>
    public bool ShowFirst { get; init; }

    /// <summary>Gets a value indicating whether the last point is highlighted.</summary>
    public bool ShowLast { get; init; }

    /// <summary>Gets a value indicating whether negative points are highlighted.</summary>
    public bool ShowNegative { get; init; }

    /// <summary>Gets the minimum axis scaling mode.</summary>
    public ExcelSparklineAxisScale MinAxisType { get; init; }

    /// <summary>Gets the maximum axis scaling mode.</summary>
    public ExcelSparklineAxisScale MaxAxisType { get; init; }

    /// <summary>Gets the manual minimum axis bound, when specified.</summary>
    public double? ManualMin { get; init; }

    /// <summary>Gets the manual maximum axis bound, when specified.</summary>
    public double? ManualMax { get; init; }

    /// <summary>Gets the series color RGB hex, when specified.</summary>
    public string? SeriesColorHex { get; init; }

    /// <summary>Gets the negative point color RGB hex, when specified.</summary>
    public string? NegativeColorHex { get; init; }

    /// <summary>Gets the axis color RGB hex, when specified.</summary>
    public string? AxisColorHex { get; init; }

    /// <summary>Gets the marker color RGB hex, when specified.</summary>
    public string? MarkersColorHex { get; init; }

    /// <summary>Gets the first point color RGB hex, when specified.</summary>
    public string? FirstColorHex { get; init; }

    /// <summary>Gets the last point color RGB hex, when specified.</summary>
    public string? LastColorHex { get; init; }

    /// <summary>Gets the high point color RGB hex, when specified.</summary>
    public string? HighColorHex { get; init; }

    /// <summary>Gets the low point color RGB hex, when specified.</summary>
    public string? LowColorHex { get; init; }

    /// <summary>Gets the sparkline entries in this group.</summary>
    public IReadOnlyList<ExcelSparklineItem> Items { get; init; } = Array.Empty<ExcelSparklineItem>();
}

/// <summary>
/// Identifies whether an Excel Slicer filters a PivotTable or an Excel Table (<c>ListObject</c>).
/// </summary>
public enum ExcelSlicerTargetKind
{
    /// <summary>Filters a PivotTable via a PivotCache tabular slicer cache.</summary>
    PivotTable = 0,

    /// <summary>Filters an Excel Table (<c>ListObject</c>) via <c>x15:tableSlicerCache</c>.</summary>
    Table = 1
}

/// <summary>
/// Sort order for items displayed inside an Excel Slicer.
/// </summary>
public enum ExcelSlicerSortOrder
{
    /// <summary>Sort items ascending (<c>ascending</c>).</summary>
    Ascending = 0,

    /// <summary>Sort items descending (<c>descending</c>).</summary>
    Descending = 1
}

/// <summary>
/// Cross-filtering display behavior for items without data in an Excel Slicer.
/// </summary>
public enum ExcelSlicerCrossFilter
{
    /// <summary>No cross-filter styling (<c>none</c>).</summary>
    None = 0,

    /// <summary>Show items with data at the top (<c>showItemsWithDataAtTop</c>).</summary>
    ShowItemsWithDataAtTop = 1,

    /// <summary>Show items with no data dimmed in place (<c>showItemsWithNoData</c>).</summary>
    ShowItemsWithNoData = 2
}

/// <summary>
/// Configures an Excel Slicer (<c>xl/slicers/slicer*.xml</c> + <c>xl/slicerCaches/slicerCache*.xml</c>)
/// bound to either a PivotTable or an Excel Table (<c>ListObject</c>).
/// </summary>
public sealed class ExcelSlicerOptions
{
    /// <summary>Gets or sets the unique slicer name (for example, <c>"Region"</c>).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional slicer cache name (defaults to <c>"Slicer_" + Name</c>).</summary>
    public string? CacheName { get; set; }

    /// <summary>Gets or sets the header caption displayed on the slicer (defaults to <see cref="SourceFieldName"/>).</summary>
    public string? Caption { get; set; }

    /// <summary>Gets or sets the source column/field name being filtered.</summary>
    public string SourceFieldName { get; set; } = string.Empty;

    /// <summary>Gets or sets whether this slicer targets a PivotTable or an Excel Table.</summary>
    public ExcelSlicerTargetKind TargetKind { get; set; } = ExcelSlicerTargetKind.PivotTable;

    /// <summary>Gets or sets the target PivotTable name or Excel Table name.</summary>
    public string TargetName { get; set; } = string.Empty;

    /// <summary>Gets or sets the 1-based column index inside the target Excel Table (used when <see cref="TargetKind"/> is <see cref="ExcelSlicerTargetKind.Table"/>).</summary>
    public int TableColumnIndex1Based { get; set; } = 1;

    /// <summary>Gets or sets the number of button columns displayed (default: <c>1</c>).</summary>
    public int ColumnCount { get; set; } = 1;

    /// <summary>Gets or sets whether the slicer header caption is visible (default: <see langword="true"/>).</summary>
    public bool ShowCaption { get; set; } = true;

    /// <summary>Gets or sets the slicer item row height in EMU (default: <c>241300</c>, approx. 19 pt).</summary>
    public long RowHeightEmu { get; set; } = 241300;

    /// <summary>Gets or sets the built-in Excel slicer style name (default: <c>"SlicerStyleLight1"</c>).</summary>
    public string StyleName { get; set; } = "SlicerStyleLight1";

    /// <summary>Gets or sets the item sort order (default: <see cref="ExcelSlicerSortOrder.Ascending"/>).</summary>
    public ExcelSlicerSortOrder SortOrder { get; set; } = ExcelSlicerSortOrder.Ascending;

    /// <summary>Gets or sets the cross-filtering display behavior (default: <see cref="ExcelSlicerCrossFilter.ShowItemsWithDataAtTop"/>).</summary>
    public ExcelSlicerCrossFilter CrossFilter { get; set; } = ExcelSlicerCrossFilter.ShowItemsWithDataAtTop;

    /// <summary>Gets the optional list of 0-based shared-item indices initially selected for a PivotTable slicer.</summary>
    public List<int> SelectedItemIndices { get; } = new();

    /// <summary>Gets or sets the optional total shared-item count for a PivotTable slicer cache.</summary>
    public int TotalItemCount { get; set; }
}

/// <summary>
/// Read model representing a parsed Excel Slicer joined with its <c>slicerCacheDefinition</c>.
/// </summary>
public sealed class ExcelSlicerReadInfo
{
    /// <summary>Gets the slicer name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the linked slicer cache name.</summary>
    public string CacheName { get; init; } = string.Empty;

    /// <summary>Gets the displayed header caption, when present.</summary>
    public string? Caption { get; init; }

    /// <summary>Gets the filtered source field name from the slicer cache.</summary>
    public string? SourceFieldName { get; init; }

    /// <summary>Gets whether the slicer targets a PivotTable or an Excel Table.</summary>
    public ExcelSlicerTargetKind TargetKind { get; init; }

    /// <summary>Gets the linked PivotTable name(s) when targeting PivotTables.</summary>
    public IReadOnlyList<string> PivotTableNames { get; init; } = Array.Empty<string>();

    /// <summary>Gets the target Excel Table ID when targeting a Table (<c>x15:tableSlicerCache/@tableId</c>).</summary>
    public int? TableId { get; init; }

    /// <summary>Gets the 1-based target Excel Table column index when targeting a Table.</summary>
    public int? TableColumnIndex1Based { get; init; }

    /// <summary>Gets the button column count.</summary>
    public int ColumnCount { get; init; } = 1;

    /// <summary>Gets a value indicating whether the header caption is shown.</summary>
    public bool ShowCaption { get; init; } = true;

    /// <summary>Gets the slicer item row height in EMU, when present.</summary>
    public long? RowHeightEmu { get; init; }

    /// <summary>Gets the slicer style name, when present.</summary>
    public string? StyleName { get; init; }

    /// <summary>Gets the slicer sort order.</summary>
    public ExcelSlicerSortOrder SortOrder { get; init; }

    /// <summary>Gets the slicer cross-filter mode.</summary>
    public ExcelSlicerCrossFilter CrossFilter { get; init; }

    /// <summary>Gets the 0-based selected item indices from tabular slicer cache items.</summary>
    public IReadOnlyList<int> SelectedItemIndices { get; init; } = Array.Empty<int>();
}

/// <summary>
/// Date granularity levels supported by an Excel Timeline (<c>x15:timeline/@level</c>).
/// </summary>
public enum ExcelTimelineLevel
{
    /// <summary>Year granularity (<c>0</c>).</summary>
    Years = 0,

    /// <summary>Quarter granularity (<c>1</c>).</summary>
    Quarters = 1,

    /// <summary>Month granularity (<c>2</c>).</summary>
    Months = 2,

    /// <summary>Day granularity (<c>3</c>).</summary>
    Days = 3
}

/// <summary>
/// Configures an Excel 2013+ Date Timeline (<c>xl/timelines/timeline*.xml</c> + <c>xl/timelineCaches/timelineCache*.xml</c>).
/// </summary>
public sealed class ExcelTimelineOptions
{
    /// <summary>Gets or sets the unique timeline name (for example, <c>"OrderDateTimeline"</c>).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional timeline cache name (defaults to <c>"NativeTimeline_" + Name</c>).</summary>
    public string? CacheName { get; set; }

    /// <summary>Gets or sets the header caption displayed on the timeline (defaults to <see cref="SourceFieldName"/>).</summary>
    public string? Caption { get; set; }

    /// <summary>Gets or sets the date field name on the backing PivotCache.</summary>
    public string SourceFieldName { get; set; } = string.Empty;

    /// <summary>Gets or sets the target PivotTable name.</summary>
    public string TargetPivotTableName { get; set; } = string.Empty;

    /// <summary>Gets or sets the displayed timeline granularity level (default: <see cref="ExcelTimelineLevel.Months"/>).</summary>
    public ExcelTimelineLevel Level { get; set; } = ExcelTimelineLevel.Months;

    /// <summary>Gets or sets the selection granularity level (default: <see cref="ExcelTimelineLevel.Months"/>).</summary>
    public ExcelTimelineLevel SelectionLevel { get; set; } = ExcelTimelineLevel.Months;

    /// <summary>Gets or sets whether the timeline header is shown (default: <see langword="true"/>).</summary>
    public bool ShowHeader { get; set; } = true;

    /// <summary>Gets or sets whether the selection range label is shown (default: <see langword="true"/>).</summary>
    public bool ShowSelectionLabel { get; set; } = true;

    /// <summary>Gets or sets whether the time level selector dropdown is shown (default: <see langword="true"/>).</summary>
    public bool ShowTimeLevel { get; set; } = true;

    /// <summary>Gets or sets whether the horizontal scrollbar is shown (default: <see langword="true"/>).</summary>
    public bool ShowHorizontalScrollbar { get; set; } = true;

    /// <summary>Gets or sets the built-in Excel timeline style name (default: <c>"TimeSlicerStyleLight1"</c>).</summary>
    public string StyleName { get; set; } = "TimeSlicerStyleLight1";

    /// <summary>Gets or sets the optional initial selection start date.</summary>
    public DateTime? SelectionStartDate { get; set; }

    /// <summary>Gets or sets the optional initial selection end date.</summary>
    public DateTime? SelectionEndDate { get; set; }

    /// <summary>Gets or sets the timeline overall lower date bound (defaults to <see cref="SelectionStartDate"/> or 2026-01-01).</summary>
    public DateTime? BoundsStartDate { get; set; }

    /// <summary>Gets or sets the timeline overall upper date bound (defaults to <see cref="SelectionEndDate"/> or 2026-12-31).</summary>
    public DateTime? BoundsEndDate { get; set; }
}

/// <summary>
/// Read model representing a parsed Excel Timeline joined with its <c>timelineCacheDefinition</c>.
/// </summary>
public sealed class ExcelTimelineReadInfo
{
    /// <summary>Gets the timeline name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the linked timeline cache name.</summary>
    public string CacheName { get; init; } = string.Empty;

    /// <summary>Gets the timeline header caption, when present.</summary>
    public string? Caption { get; init; }

    /// <summary>Gets the filtered date field name from the timeline cache.</summary>
    public string? SourceFieldName { get; init; }

    /// <summary>Gets the linked PivotTable names.</summary>
    public IReadOnlyList<string> PivotTableNames { get; init; } = Array.Empty<string>();

    /// <summary>Gets the displayed time granularity level.</summary>
    public ExcelTimelineLevel Level { get; init; } = ExcelTimelineLevel.Months;

    /// <summary>Gets the selection granularity level.</summary>
    public ExcelTimelineLevel SelectionLevel { get; init; } = ExcelTimelineLevel.Months;

    /// <summary>Gets a value indicating whether the header is displayed.</summary>
    public bool ShowHeader { get; init; } = true;

    /// <summary>Gets a value indicating whether the selection label is displayed.</summary>
    public bool ShowSelectionLabel { get; init; } = true;

    /// <summary>Gets a value indicating whether the time level dropdown is displayed.</summary>
    public bool ShowTimeLevel { get; init; } = true;

    /// <summary>Gets a value indicating whether the horizontal scrollbar is displayed.</summary>
    public bool ShowHorizontalScrollbar { get; init; } = true;

    /// <summary>Gets the built-in timeline style name, when present.</summary>
    public string? StyleName { get; init; }

    /// <summary>Gets the active selection start date, when present.</summary>
    public DateTime? SelectionStartDate { get; init; }

    /// <summary>Gets the active selection end date, when present.</summary>
    public DateTime? SelectionEndDate { get; init; }

    /// <summary>Gets the timeline lower date bound, when present.</summary>
    public DateTime? BoundsStartDate { get; init; }

    /// <summary>Gets the timeline upper date bound, when present.</summary>
    public DateTime? BoundsEndDate { get; init; }
}

/// <summary>
/// Display calculation modes for PivotTable value fields (<c>dataField/@showDataAs</c>).
/// </summary>
public enum PivotShowDataAs
{
    /// <summary>Raw aggregated value (<c>normal</c>).</summary>
    Normal = 0,

    /// <summary>Difference from a base item (<c>difference</c>).</summary>
    Difference = 1,

    /// <summary>Percentage of a base item (<c>percent</c>).</summary>
    Percent = 2,

    /// <summary>Percentage difference from a base item (<c>percentDiff</c>).</summary>
    PercentDiff = 3,

    /// <summary>Running total in a base field (<c>runTotal</c>).</summary>
    RunningTotal = 4,

    /// <summary>Percentage of row total (<c>percentOfRow</c>).</summary>
    PercentOfRow = 5,

    /// <summary>Percentage of column total (<c>percentOfCol</c>).</summary>
    PercentOfCol = 6,

    /// <summary>Percentage of grand total (<c>percentOfTotal</c>).</summary>
    PercentOfTotal = 7,

    /// <summary>Index value (<c>index</c>).</summary>
    Index = 8
}

/// <summary>
/// Report layout forms for an Excel PivotTable.
/// </summary>
public enum PivotTableLayout
{
    /// <summary>Compact form (<c>compact="1" outline="1"</c>).</summary>
    Compact = 0,

    /// <summary>Outline form (<c>compact="0" outline="1"</c>).</summary>
    Outline = 1,

    /// <summary>Tabular form (<c>compact="0" outline="0"</c>).</summary>
    Tabular = 2
}

/// <summary>
/// Sort order for items in a PivotTable axis field (<c>pivotField/@sortType</c>).
/// </summary>
public enum PivotFieldSortOrder
{
    /// <summary>Manual sort order (<c>manual</c>).</summary>
    Manual = 0,

    /// <summary>Ascending sort order (<c>ascending</c>).</summary>
    Ascending = 1,

    /// <summary>Descending sort order (<c>descending</c>).</summary>
    Descending = 2
}

/// <summary>
/// Grouping interval kinds for a PivotCache field (<c>fieldGroup/rangePr/@groupBy</c>).
/// </summary>
public enum PivotFieldGroupBy
{
    /// <summary>Numeric range bucketing (<c>range</c>).</summary>
    Range = 0,

    /// <summary>Group dates by seconds (<c>seconds</c>).</summary>
    Seconds = 1,

    /// <summary>Group dates by minutes (<c>minutes</c>).</summary>
    Minutes = 2,

    /// <summary>Group dates by hours (<c>hours</c>).</summary>
    Hours = 3,

    /// <summary>Group dates by days (<c>days</c>).</summary>
    Days = 4,

    /// <summary>Group dates by months (<c>months</c>).</summary>
    Months = 5,

    /// <summary>Group dates by quarters (<c>quarters</c>).</summary>
    Quarters = 6,

    /// <summary>Group dates by years (<c>years</c>).</summary>
    Years = 7
}

/// <summary>
/// Configures sort order, layout overrides, and range/date grouping for an individual PivotTable field.
/// </summary>
public sealed class PivotFieldOptions
{
    /// <summary>Gets or sets the field sort order.</summary>
    public PivotFieldSortOrder SortOrder { get; set; } = PivotFieldSortOrder.Manual;

    /// <summary>Gets or sets an optional per-field compact override.</summary>
    public bool? Compact { get; set; }

    /// <summary>Gets or sets an optional per-field outline override.</summary>
    public bool? Outline { get; set; }

    /// <summary>Gets or sets whether subtotals appear at the top of each group (<c>subtotalTop</c>).</summary>
    public bool? SubtotalTop { get; set; }

    /// <summary>Gets or sets an optional grouping kind (<c>fieldGroup/rangePr/@groupBy</c>).</summary>
    public PivotFieldGroupBy? GroupBy { get; set; }

    /// <summary>Gets or sets the lower numeric bound when grouping by <see cref="PivotFieldGroupBy.Range"/>.</summary>
    public double? GroupStartNum { get; set; }

    /// <summary>Gets or sets the upper numeric bound when grouping by <see cref="PivotFieldGroupBy.Range"/>.</summary>
    public double? GroupEndNum { get; set; }

    /// <summary>Gets or sets the start date when grouping by date intervals.</summary>
    public DateTime? GroupStartDate { get; set; }

    /// <summary>Gets or sets the end date when grouping by date intervals.</summary>
    public DateTime? GroupEndDate { get; set; }

    /// <summary>Gets or sets the numeric or day bucket interval (<c>groupInterval</c>, default: <c>1</c>).</summary>
    public double? GroupInterval { get; set; }
}

/// <summary>
/// Defines a PivotTable calculated field (<c>&lt;cacheField formula="..." databaseField="0"/&gt;</c>).
/// </summary>
/// <param name="Name">Calculated field name.</param>
/// <param name="Formula">Excel PivotTable calculated field formula (for example, <c>"Revenue - Cost"</c>).</param>
/// <param name="NumberFormat">Optional custom number format code.</param>
/// <param name="AddToValues">Whether to automatically add the calculated field to <c>&lt;dataFields&gt;</c>.</param>
/// <param name="CustomValueName">Optional custom caption in <c>&lt;dataFields&gt;</c>.</param>
public sealed record PivotCalculatedFieldModel(
    string Name,
    string Formula,
    string? NumberFormat = null,
    bool AddToValues = true,
    string? CustomValueName = null);

/// <summary>
/// Read model describing a single PivotTable axis or cache field.
/// </summary>
public sealed class ExcelPivotFieldReadInfo
{
    /// <summary>Gets the 0-based field index in the backing PivotCache.</summary>
    public int FieldIndex { get; init; }

    /// <summary>Gets the field name from the backing PivotCache.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the assigned axis (<c>"axisRow"</c>, <c>"axisCol"</c>, <c>"axisPage"</c>, or <see langword="null"/>).</summary>
    public string? Axis { get; init; }

    /// <summary>Gets a value indicating whether this field is referenced as a data value field.</summary>
    public bool IsDataField { get; init; }

    /// <summary>Gets the configured sort order (<c>pivotField/@sortType</c>).</summary>
    public PivotFieldSortOrder SortOrder { get; init; }

    /// <summary>Gets the grouping kind parsed from <c>cacheField/fieldGroup/rangePr/@groupBy</c>, when grouped.</summary>
    public PivotFieldGroupBy? GroupBy { get; init; }

    /// <summary>Gets the numeric group interval, when grouped.</summary>
    public double? GroupInterval { get; init; }

    /// <summary>Gets the numeric start value, when grouped by numeric range.</summary>
    public double? GroupStartNum { get; init; }

    /// <summary>Gets the numeric end value, when grouped by numeric range.</summary>
    public double? GroupEndNum { get; init; }

    /// <summary>Gets the start date, when grouped by date interval.</summary>
    public DateTime? GroupStartDate { get; init; }

    /// <summary>Gets the end date, when grouped by date interval.</summary>
    public DateTime? GroupEndDate { get; init; }
}

/// <summary>
/// Read model describing a PivotTable value field (<c>&lt;dataField&gt;</c>).
/// </summary>
public sealed class ExcelPivotDataFieldReadInfo
{
    /// <summary>Gets the displayed value caption (<c>dataField/@name</c>).</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the 0-based cache field index (<c>dataField/@fld</c>).</summary>
    public int FieldIndex { get; init; }

    /// <summary>Gets the source cache field name.</summary>
    public string SourceFieldName { get; init; } = string.Empty;

    /// <summary>Gets the aggregation function (<c>dataField/@subtotal</c>).</summary>
    public PivotAggregation Aggregation { get; init; } = PivotAggregation.Sum;

    /// <summary>Gets the display calculation mode (<c>dataField/@showDataAs</c>).</summary>
    public PivotShowDataAs ShowDataAs { get; init; } = PivotShowDataAs.Normal;

    /// <summary>Gets the optional base field index for relative display calculations.</summary>
    public int? BaseFieldIndex { get; init; }

    /// <summary>Gets the optional base item index for relative display calculations.</summary>
    public int? BaseItemIndex { get; init; }

    /// <summary>Gets the optional number format ID.</summary>
    public int? NumberFormatId { get; init; }
}

/// <summary>
/// Read model describing a calculated field in a PivotCache (<c>&lt;cacheField formula="..."/&gt;</c>).
/// </summary>
/// <param name="Name">Calculated field name.</param>
/// <param name="Formula">Calculated field formula expression.</param>
/// <param name="FieldIndex">Zero-based index in <c>&lt;cacheFields&gt;</c>.</param>
public sealed record ExcelPivotCalculatedFieldReadInfo(string Name, string Formula, int FieldIndex);

/// <summary>
/// Read model representing a complete PivotTable joined with its <c>pivotCacheDefinition</c>.
/// </summary>
public sealed class ExcelPivotTableReadInfo
{
    /// <summary>Gets the PivotTable name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the worksheet name hosting this PivotTable.</summary>
    public string SheetName { get; init; } = string.Empty;

    /// <summary>Gets the PivotTable OPC part path.</summary>
    public string PartPath { get; init; } = string.Empty;

    /// <summary>Gets the PivotCache ID (<c>cacheId</c>).</summary>
    public int CacheId { get; init; }

    /// <summary>Gets the PivotTable target location range (<c>location/@ref</c>).</summary>
    public string LocationRef { get; init; } = string.Empty;

    /// <summary>Gets the source worksheet name from <c>worksheetSource/@sheet</c>, when present.</summary>
    public string? SourceSheetName { get; init; }

    /// <summary>Gets the source range reference from <c>worksheetSource/@ref</c>, when present.</summary>
    public string? SourceRangeRef { get; init; }

    /// <summary>Gets the applied PivotTable style name, when present.</summary>
    public string? StyleName { get; init; }

    /// <summary>Gets the resolved PivotTable report layout form.</summary>
    public PivotTableLayout Layout { get; init; } = PivotTableLayout.Tabular;

    /// <summary>Gets a value indicating whether row grand totals are enabled.</summary>
    public bool ShowRowGrandTotals { get; init; } = true;

    /// <summary>Gets a value indicating whether column grand totals are enabled.</summary>
    public bool ShowColumnGrandTotals { get; init; } = true;

    /// <summary>Gets the source cache record count.</summary>
    public int RecordCount { get; init; }

    /// <summary>Gets the names of fields assigned to the row axis.</summary>
    public IReadOnlyList<string> RowFields { get; init; } = Array.Empty<string>();

    /// <summary>Gets the names of fields assigned to the column axis.</summary>
    public IReadOnlyList<string> ColumnFields { get; init; } = Array.Empty<string>();

    /// <summary>Gets the names of fields assigned to the page/filter axis.</summary>
    public IReadOnlyList<string> FilterFields { get; init; } = Array.Empty<string>();

    /// <summary>Gets all parsed value/data fields.</summary>
    public IReadOnlyList<ExcelPivotDataFieldReadInfo> DataFields { get; init; } = Array.Empty<ExcelPivotDataFieldReadInfo>();

    /// <summary>Gets all parsed cache and pivot field descriptors.</summary>
    public IReadOnlyList<ExcelPivotFieldReadInfo> Fields { get; init; } = Array.Empty<ExcelPivotFieldReadInfo>();

    /// <summary>Gets all calculated fields defined in the backing PivotCache.</summary>
    public IReadOnlyList<ExcelPivotCalculatedFieldReadInfo> CalculatedFields { get; init; } = Array.Empty<ExcelPivotCalculatedFieldReadInfo>();
}
