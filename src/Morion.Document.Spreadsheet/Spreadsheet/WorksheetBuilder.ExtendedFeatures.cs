using System;
using System.Collections.Generic;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

public sealed partial class WorksheetBuilder
{
    private List<ExcelSparklineGroupOptions>? _sparklineGroups;
    private List<ExcelSlicerOptions>? _slicers;
    private List<ExcelTimelineOptions>? _timelines;
    private List<SpreadsheetShapeOptions>? _shapes;
    private List<SpreadsheetConnectorOptions>? _connectors;
    private List<SpreadsheetGroupOptions>? _shapeGroups;
    private List<WorksheetExtendedChartModel>? _extendedCharts;
    private List<ExcelQueryTableOptions>? _queryTables;

    internal IReadOnlyList<ExcelSparklineGroupOptions> SparklineGroups =>
        _sparklineGroups ?? (IReadOnlyList<ExcelSparklineGroupOptions>)Array.Empty<ExcelSparklineGroupOptions>();
    internal IReadOnlyList<ExcelSlicerOptions> Slicers =>
        _slicers ?? (IReadOnlyList<ExcelSlicerOptions>)Array.Empty<ExcelSlicerOptions>();
    internal IReadOnlyList<ExcelTimelineOptions> Timelines =>
        _timelines ?? (IReadOnlyList<ExcelTimelineOptions>)Array.Empty<ExcelTimelineOptions>();
    internal IReadOnlyList<SpreadsheetShapeOptions> Shapes =>
        _shapes ?? (IReadOnlyList<SpreadsheetShapeOptions>)Array.Empty<SpreadsheetShapeOptions>();
    internal IReadOnlyList<SpreadsheetConnectorOptions> Connectors =>
        _connectors ?? (IReadOnlyList<SpreadsheetConnectorOptions>)Array.Empty<SpreadsheetConnectorOptions>();
    internal IReadOnlyList<SpreadsheetGroupOptions> ShapeGroups =>
        _shapeGroups ?? (IReadOnlyList<SpreadsheetGroupOptions>)Array.Empty<SpreadsheetGroupOptions>();
    internal IReadOnlyList<WorksheetExtendedChartModel> ExtendedCharts =>
        _extendedCharts ?? (IReadOnlyList<WorksheetExtendedChartModel>)Array.Empty<WorksheetExtendedChartModel>();
    internal IReadOnlyList<ExcelQueryTableOptions> QueryTables =>
        _queryTables ?? (IReadOnlyList<ExcelQueryTableOptions>)Array.Empty<ExcelQueryTableOptions>();

    internal bool HasExtendedDrawingObjects =>
        (_shapes is { Count: > 0 }) ||
        (_connectors is { Count: > 0 }) ||
        (_shapeGroups is { Count: > 0 }) ||
        (_extendedCharts is { Count: > 0 });

    internal bool HasExtendedOoxmlFeatures =>
        HasExtendedDrawingObjects ||
        (_sparklineGroups is { Count: > 0 }) ||
        (_slicers is { Count: > 0 }) ||
        (_timelines is { Count: > 0 }) ||
        (_queryTables is { Count: > 0 });

    /// <summary>Adds an Office 2010+ Sparkline group (<c>x14:sparklineGroups</c>) to this worksheet.</summary>
    public WorksheetBuilder AddSparklineGroup(Action<ExcelSparklineGroupOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelSparklineGroupOptions();
        configure(opts);
        return AddSparklineGroup(opts);
    }

    /// <summary>Adds a preconfigured Office 2010+ Sparkline group to this worksheet.</summary>
    public WorksheetBuilder AddSparklineGroup(ExcelSparklineGroupOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Items.Count == 0)
        {
            throw new ArgumentException("Sparkline group must contain at least one sparkline item.", nameof(options));
        }

        (_sparklineGroups ??= new List<ExcelSparklineGroupOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds an Excel Slicer (<c>SlicersPart</c> + <c>SlicerCachePart</c>) targeting a PivotTable or Excel Table.</summary>
    public WorksheetBuilder AddSlicer(Action<ExcelSlicerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelSlicerOptions();
        configure(opts);
        return AddSlicer(opts);
    }

    /// <summary>Adds a preconfigured Excel Slicer to this worksheet.</summary>
    public WorksheetBuilder AddSlicer(ExcelSlicerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.SourceFieldName);
        (_slicers ??= new List<ExcelSlicerOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds an Excel 2013+ Date Timeline (<c>TimeLinePart</c> + <c>TimeLineCachePart</c>) targeting a PivotTable.</summary>
    public WorksheetBuilder AddTimeline(Action<ExcelTimelineOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelTimelineOptions();
        configure(opts);
        return AddTimeline(opts);
    }

    /// <summary>Adds a preconfigured Excel 2013+ Date Timeline to this worksheet.</summary>
    public WorksheetBuilder AddTimeline(ExcelTimelineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.SourceFieldName);
        (_timelines ??= new List<ExcelTimelineOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds a DrawingML AutoShape or text box (<c>xdr:sp</c>) to this worksheet.</summary>
    public WorksheetBuilder AddShape(Action<SpreadsheetShapeOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SpreadsheetShapeOptions();
        configure(opts);
        return AddShape(opts);
    }

    /// <summary>Adds a preconfigured DrawingML AutoShape or text box (<c>xdr:sp</c>) to this worksheet.</summary>
    public WorksheetBuilder AddShape(SpreadsheetShapeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        (_shapes ??= new List<SpreadsheetShapeOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds a DrawingML connector line or arrow (<c>xdr:cxnSp</c>) to this worksheet.</summary>
    public WorksheetBuilder AddConnector(Action<SpreadsheetConnectorOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SpreadsheetConnectorOptions();
        configure(opts);
        return AddConnector(opts);
    }

    /// <summary>Adds a preconfigured DrawingML connector line or arrow (<c>xdr:cxnSp</c>) to this worksheet.</summary>
    public WorksheetBuilder AddConnector(SpreadsheetConnectorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        (_connectors ??= new List<SpreadsheetConnectorOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds a grouped DrawingML shape container (<c>xdr:grpSp</c>) to this worksheet.</summary>
    public WorksheetBuilder AddShapeGroup(Action<SpreadsheetGroupOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new SpreadsheetGroupOptions();
        configure(opts);
        return AddShapeGroup(opts);
    }

    /// <summary>Adds a preconfigured grouped DrawingML shape container (<c>xdr:grpSp</c>) to this worksheet.</summary>
    public WorksheetBuilder AddShapeGroup(SpreadsheetGroupOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        (_shapeGroups ??= new List<SpreadsheetGroupOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>
    /// Adds an Office 2016+ extended chart (<c>cx:*</c> Waterfall, Treemap, Sunburst, Histogram, BoxWhisker, or Funnel)
    /// anchored between <paramref name="fromCell"/> and <paramref name="toCell"/>.
    /// </summary>
    public WorksheetBuilder AddExtendedChart(
        ExtendedChartModel model,
        string fromCell = "E2",
        string toCell = "L16",
        string? name = null) =>
        AddExtendedChart(model, SpreadsheetDrawingAnchor.TwoCell(fromCell, toCell), name);

    /// <summary>
    /// Adds an Office 2016+ extended chart (<c>cx:*</c>) using an explicit <see cref="SpreadsheetDrawingAnchor"/>.
    /// </summary>
    public WorksheetBuilder AddExtendedChart(
        ExtendedChartModel model,
        SpreadsheetDrawingAnchor anchor,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(anchor);
        (_extendedCharts ??= new List<WorksheetExtendedChartModel>()).Add(
            new WorksheetExtendedChartModel(model, anchor, name));
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds a worksheet QueryTable (<c>xl/queryTables/queryTable*.xml</c>) linked to a workbook data connection.</summary>
    public WorksheetBuilder AddQueryTable(Action<ExcelQueryTableOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelQueryTableOptions();
        configure(opts);
        return AddQueryTable(opts);
    }

    /// <summary>Adds a preconfigured worksheet QueryTable to this worksheet.</summary>
    public WorksheetBuilder AddQueryTable(ExcelQueryTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        (_queryTables ??= new List<ExcelQueryTableOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }
}

public sealed partial class WorkbookBuilder
{
    private List<ExcelChartSheetOptions>? _chartSheets;
    private List<ExcelExternalLinkOptions>? _externalLinks;
    private List<ExcelConnectionOptions>? _connections;

    internal IReadOnlyList<ExcelChartSheetOptions> ChartSheets =>
        _chartSheets ?? (IReadOnlyList<ExcelChartSheetOptions>)Array.Empty<ExcelChartSheetOptions>();
    internal IReadOnlyList<ExcelExternalLinkOptions> ExternalLinks =>
        _externalLinks ?? (IReadOnlyList<ExcelExternalLinkOptions>)Array.Empty<ExcelExternalLinkOptions>();
    internal IReadOnlyList<ExcelConnectionOptions> Connections =>
        _connections ?? (IReadOnlyList<ExcelConnectionOptions>)Array.Empty<ExcelConnectionOptions>();

    internal bool HasExtendedOoxmlFeatures =>
        (_chartSheets is { Count: > 0 }) ||
        (_externalLinks is { Count: > 0 }) ||
        (_connections is { Count: > 0 }) ||
        Metadata.CustomProperties.Count > 0 ||
        Metadata.HasExtendedAppProperties;

    /// <summary>Adds a dedicated Chartsheet (<c>xl/chartsheets/sheet*.xml</c>) configured with a DrawingML <see cref="ChartBuilder"/>.</summary>
    public WorkbookBuilder AddChartSheet(
        string name,
        Action<ChartBuilder> configureChart,
        Action<ExcelChartSheetOptions>? configureSheet = null)
    {
        ArgumentNullException.ThrowIfNull(configureChart);
        var chart = new ChartBuilder();
        if (Theme is not null)
        {
            chart.WithTheme(Theme);
        }
        configureChart(chart);
        return AddChartSheet(name, chart, configureSheet);
    }

    /// <summary>Adds a dedicated Chartsheet (<c>xl/chartsheets/sheet*.xml</c>) hosting a DrawingML <see cref="ChartBuilder"/>.</summary>
    public WorkbookBuilder AddChartSheet(
        string name,
        ChartBuilder chart,
        Action<ExcelChartSheetOptions>? configureSheet = null)
    {
        ArgumentNullException.ThrowIfNull(chart);
        string safeName = SpreadsheetReferenceHelper.SanitizeSheetName(
            name, _usedSheetNames, Sheets.Count + ChartSheets.Count + 1);
        var opts = new ExcelChartSheetOptions
        {
            Name = safeName,
            Chart = chart
        };
        configureSheet?.Invoke(opts);
        opts.Name = safeName;
        (_chartSheets ??= new List<ExcelChartSheetOptions>()).Add(opts);
        return this;
    }

    /// <summary>Adds a dedicated Chartsheet (<c>xl/chartsheets/sheet*.xml</c>) hosting an Office 2016+ <see cref="ExtendedChartModel"/>.</summary>
    public WorkbookBuilder AddChartSheet(
        string name,
        ExtendedChartModel extendedChart,
        Action<ExcelChartSheetOptions>? configureSheet = null)
    {
        ArgumentNullException.ThrowIfNull(extendedChart);
        string safeName = SpreadsheetReferenceHelper.SanitizeSheetName(
            name, _usedSheetNames, Sheets.Count + ChartSheets.Count + 1);
        var opts = new ExcelChartSheetOptions
        {
            Name = safeName,
            ExtendedChart = extendedChart
        };
        configureSheet?.Invoke(opts);
        opts.Name = safeName;
        (_chartSheets ??= new List<ExcelChartSheetOptions>()).Add(opts);
        return this;
    }

    /// <summary>Adds an external workbook link (<c>xl/externalLinks/externalLink*.xml</c>) with optional cached sheet values.</summary>
    public WorkbookBuilder AddExternalLink(Action<ExcelExternalLinkOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelExternalLinkOptions();
        configure(opts);
        return AddExternalLink(opts);
    }

    /// <summary>Adds a preconfigured external workbook link to this workbook.</summary>
    public WorkbookBuilder AddExternalLink(ExcelExternalLinkOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.TargetPath);
        (_externalLinks ??= new List<ExcelExternalLinkOptions>()).Add(options);
        return this;
    }

    /// <summary>Adds a workbook external data connection (<c>xl/connections.xml</c>).</summary>
    public WorkbookBuilder AddConnection(Action<ExcelConnectionOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opts = new ExcelConnectionOptions();
        configure(opts);
        return AddConnection(opts);
    }

    /// <summary>Adds a preconfigured workbook external data connection to this workbook.</summary>
    public WorkbookBuilder AddConnection(ExcelConnectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        (_connections ??= new List<ExcelConnectionOptions>()).Add(options);
        return this;
    }
}
