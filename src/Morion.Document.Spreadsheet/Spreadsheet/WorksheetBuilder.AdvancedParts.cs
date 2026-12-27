using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Charts;
using Morion.Document.Diagrams;

namespace Morion.Document.Spreadsheet;

public sealed partial class WorksheetBuilder
{
    private ExcelSheetFormatPropertiesOptions? _sheetFormatProperties;
    private bool? _sheetCalcFullCalcOnLoad;
    private List<ExcelIgnoredErrorOptions>? _ignoredErrors;
    private List<ExcelScenarioOptions>? _scenarios;
    private int? _scenariosCurrent;
    private int? _scenariosShow;
    private string? _scenariosSqref;
    private List<ExcelCustomSheetViewOptions>? _customSheetViews;
    private ExcelDataConsolidateOptions? _dataConsolidate;
    private ExcelPhoneticPropertiesOptions? _phoneticProperties;
    private List<string>? _cellWatches;
    private List<ExcelOleObjectOptions>? _oleObjects;
    private List<ExcelSingleCellTableEntryOptions>? _singleCellTables;
    private ExcelWorksheetSortMapOptions? _sortMap;
    private List<ExcelNamedSheetViewOptions>? _namedSheetViews;
    private List<WorksheetSmartArtModel>? _smartArtDiagrams;

    internal ExcelSheetFormatPropertiesOptions? SheetFormatPropertiesConfig => _sheetFormatProperties;
    internal bool? SheetCalcFullCalcOnLoadValue => _sheetCalcFullCalcOnLoad;
    internal IReadOnlyList<ExcelIgnoredErrorOptions> IgnoredErrors =>
        _ignoredErrors ?? (IReadOnlyList<ExcelIgnoredErrorOptions>)Array.Empty<ExcelIgnoredErrorOptions>();
    internal IReadOnlyList<ExcelScenarioOptions> Scenarios =>
        _scenarios ?? (IReadOnlyList<ExcelScenarioOptions>)Array.Empty<ExcelScenarioOptions>();
    internal int? ScenariosCurrent => _scenariosCurrent;
    internal int? ScenariosShow => _scenariosShow;
    internal string? ScenariosSqref => _scenariosSqref;
    internal IReadOnlyList<ExcelCustomSheetViewOptions> CustomSheetViews =>
        _customSheetViews ?? (IReadOnlyList<ExcelCustomSheetViewOptions>)Array.Empty<ExcelCustomSheetViewOptions>();
    internal ExcelDataConsolidateOptions? DataConsolidateConfig => _dataConsolidate;
    internal ExcelPhoneticPropertiesOptions? PhoneticPropertiesConfig => _phoneticProperties;
    internal IReadOnlyList<string> CellWatches =>
        _cellWatches ?? (IReadOnlyList<string>)Array.Empty<string>();
    internal IReadOnlyList<ExcelOleObjectOptions> OleObjects =>
        _oleObjects ?? (IReadOnlyList<ExcelOleObjectOptions>)Array.Empty<ExcelOleObjectOptions>();
    internal IReadOnlyList<ExcelSingleCellTableEntryOptions> SingleCellTables =>
        _singleCellTables ?? (IReadOnlyList<ExcelSingleCellTableEntryOptions>)Array.Empty<ExcelSingleCellTableEntryOptions>();
    internal ExcelWorksheetSortMapOptions? SortMapConfig => _sortMap;
    internal IReadOnlyList<ExcelNamedSheetViewOptions> NamedSheetViews =>
        _namedSheetViews ?? (IReadOnlyList<ExcelNamedSheetViewOptions>)Array.Empty<ExcelNamedSheetViewOptions>();
    internal IReadOnlyList<WorksheetSmartArtModel> SmartArtDiagrams =>
        _smartArtDiagrams ?? (IReadOnlyList<WorksheetSmartArtModel>)Array.Empty<WorksheetSmartArtModel>();

    internal bool HasSmartArtDiagrams => _smartArtDiagrams is { Count: > 0 };

    internal bool HasAdvancedPartsFeatures =>
        _sheetFormatProperties is not null ||
        _sheetCalcFullCalcOnLoad.HasValue ||
        (_ignoredErrors is { Count: > 0 }) ||
        (_scenarios is { Count: > 0 }) ||
        (_customSheetViews is { Count: > 0 }) ||
        _dataConsolidate is not null ||
        _phoneticProperties is not null ||
        (_cellWatches is { Count: > 0 }) ||
        (_oleObjects is { Count: > 0 }) ||
        (_singleCellTables is { Count: > 0 }) ||
        _sortMap is not null ||
        (_namedSheetViews is { Count: > 0 }) ||
        HasSmartArtDiagrams;

    /// <summary>Configures worksheet default row/column format properties (<c>&lt;sheetFormatPr&gt;</c>).</summary>
    public WorksheetBuilder WithSheetFormatProperties(Action<ExcelSheetFormatPropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _sheetFormatProperties ??= new ExcelSheetFormatPropertiesOptions();
        configure(_sheetFormatProperties);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Configures worksheet calculation properties (<c>&lt;sheetCalcPr fullCalcOnLoad="..."/&gt;</c>).</summary>
    public WorksheetBuilder WithSheetCalcProperties(bool fullCalcOnLoad = true)
    {
        _sheetCalcFullCalcOnLoad = fullCalcOnLoad;
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds an ignored error rule (<c>&lt;ignoredErrors&gt;&lt;ignoredError/&gt;</c>) to this worksheet.</summary>
    public WorksheetBuilder AddIgnoredError(Action<ExcelIgnoredErrorOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opt = new ExcelIgnoredErrorOptions();
        configure(opt);
        return AddIgnoredError(opt);
    }

    /// <summary>Adds a preconfigured ignored error rule to this worksheet.</summary>
    public WorksheetBuilder AddIgnoredError(ExcelIgnoredErrorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Sqref);
        (_ignoredErrors ??= new List<ExcelIgnoredErrorOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds a What-If Analysis scenario (<c>&lt;scenarios&gt;&lt;scenario&gt;</c>) to this worksheet.</summary>
    public WorksheetBuilder AddScenario(Action<ExcelScenarioOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opt = new ExcelScenarioOptions();
        configure(opt);
        return AddScenario(opt);
    }

    /// <summary>Adds a preconfigured What-If Analysis scenario to this worksheet.</summary>
    public WorksheetBuilder AddScenario(ExcelScenarioOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Name);
        if (options.InputCells.Count == 0)
            throw new ArgumentException("Scenario must define at least one input cell.", nameof(options));

        (_scenarios ??= new List<ExcelScenarioOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Sets the active/shown scenario indices and optional <c>sqref</c> on <c>&lt;scenarios&gt;</c>.</summary>
    public WorksheetBuilder SetScenariosDisplay(int? currentIndex = null, int? showIndex = null, string? sqref = null)
    {
        _scenariosCurrent = currentIndex;
        _scenariosShow = showIndex;
        _scenariosSqref = string.IsNullOrWhiteSpace(sqref) ? null : sqref.Trim();
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds a worksheet custom sheet view (<c>&lt;customSheetViews&gt;&lt;customSheetView&gt;</c>).</summary>
    public WorksheetBuilder AddCustomSheetView(Action<ExcelCustomSheetViewOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opt = new ExcelCustomSheetViewOptions();
        configure(opt);
        (_customSheetViews ??= new List<ExcelCustomSheetViewOptions>()).Add(opt);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Configures worksheet data consolidation (<c>&lt;dataConsolidate&gt;</c>).</summary>
    public WorksheetBuilder WithDataConsolidate(Action<ExcelDataConsolidateOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _dataConsolidate ??= new ExcelDataConsolidateOptions();
        configure(_dataConsolidate);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Configures worksheet phonetic guide properties (<c>&lt;phoneticPr&gt;</c>).</summary>
    public WorksheetBuilder WithPhoneticProperties(Action<ExcelPhoneticPropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _phoneticProperties ??= new ExcelPhoneticPropertiesOptions();
        configure(_phoneticProperties);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds a cell watch expression (<c>&lt;cellWatches&gt;&lt;cellWatch r="..."/&gt;</c>) for Watch Window monitoring.</summary>
    public WorksheetBuilder AddCellWatch(string cellRef)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        string norm = SpreadsheetReferenceHelper.ToCellRef(r, c);
        List<string> watches = _cellWatches ??= new List<string>();
        if (!watches.Exists(existing => string.Equals(existing, norm, StringComparison.OrdinalIgnoreCase)))
        {
            watches.Add(norm);
        }
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds multiple cell watches to this worksheet.</summary>
    public WorksheetBuilder AddCellWatches(params string[] cellRefs)
    {
        ArgumentNullException.ThrowIfNull(cellRefs);
        for (int i = 0; i < cellRefs.Length; i++) AddCellWatch(cellRefs[i]);
        return this;
    }

    /// <summary>Adds an offline embedded OLE object (<c>&lt;oleObjects&gt;&lt;oleObject&gt;</c> + <c>EmbeddedObjectPart</c>) to this worksheet.</summary>
    public WorksheetBuilder AddOleObject(Action<ExcelOleObjectOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opt = new ExcelOleObjectOptions();
        configure(opt);
        return AddOleObject(opt);
    }

    /// <summary>Adds a preconfigured offline embedded OLE object to this worksheet.</summary>
    public WorksheetBuilder AddOleObject(ExcelOleObjectOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.ProgId);
        if (options.PayloadBytes is null || options.PayloadBytes.Length == 0)
            throw new ArgumentException("OLE object payload bytes cannot be empty.", nameof(options));
        (_oleObjects ??= new List<ExcelOleObjectOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds a single-cell XML map binding (<c>xl/tables/tableSingleCellsN.xml</c> / <c>SingleCellTablePart</c>).</summary>
    public WorksheetBuilder AddSingleCellTableEntry(Action<ExcelSingleCellTableEntryOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opt = new ExcelSingleCellTableEntryOptions();
        configure(opt);
        return AddSingleCellTableEntry(opt);
    }

    /// <summary>Adds a preconfigured single-cell XML map binding to this worksheet.</summary>
    public WorksheetBuilder AddSingleCellTableEntry(ExcelSingleCellTableEntryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.CellRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.XPath);
        (_singleCellTables ??= new List<ExcelSingleCellTableEntryOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Configures a worksheet sort map (<c>xl/sortMap*.xml</c> / <c>WorksheetSortMapPart</c>).</summary>
    public WorksheetBuilder WithSortMap(Action<ExcelWorksheetSortMapOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _sortMap ??= new ExcelWorksheetSortMapOptions();
        configure(_sortMap);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Adds an Excel 365 Named Sheet View (<c>xl/namedSheetViews/namedSheetView*.xml</c> / <c>NamedSheetViewsPart</c>).</summary>
    public WorksheetBuilder AddNamedSheetView(Action<ExcelNamedSheetViewOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var opt = new ExcelNamedSheetViewOptions();
        configure(opt);
        return AddNamedSheetView(opt);
    }

    /// <summary>Adds a preconfigured Excel 365 Named Sheet View to this worksheet.</summary>
    public WorksheetBuilder AddNamedSheetView(ExcelNamedSheetViewOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Name);
        (_namedSheetViews ??= new List<ExcelNamedSheetViewOptions>()).Add(options);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>Attaches binary printer settings (<c>xl/printerSettings/printerSettingsN.bin</c>) linked via <c>pageSetup/@r:id</c>.</summary>
    public WorksheetBuilder WithPrinterSettings(byte[] devModeBytes)
    {
        PageSetupConfig.PrinterSettings(devModeBytes);
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>
    /// Adds a DrawingML SmartArt diagram (5 <c>dgm:*</c> / <c>dsp:*</c> parts) anchored between
    /// <paramref name="fromCell"/> and <paramref name="toCell"/>.
    /// </summary>
    public WorksheetBuilder AddSmartArt(
        SmartArtDiagramModel model,
        string fromCell = "B2",
        string toCell = "I14",
        string? name = null) =>
        AddSmartArt(model, SpreadsheetDrawingAnchor.TwoCell(fromCell, toCell), name);

    /// <summary>Adds a DrawingML SmartArt diagram using an explicit <see cref="SpreadsheetDrawingAnchor"/>.</summary>
    public WorksheetBuilder AddSmartArt(
        SmartArtDiagramModel model,
        SpreadsheetDrawingAnchor anchor,
        string? name = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(anchor);
        (_smartArtDiagrams ??= new List<WorksheetSmartArtModel>()).Add(new WorksheetSmartArtModel(model, anchor, name));
        MarkRichOoxmlFeature();
        return this;
    }

    /// <summary>
    /// Adds a PivotChart linked to a PivotTable via <c>c:pivotSource</c> anchored between
    /// <paramref name="fromCell"/> and <paramref name="toCell"/>.
    /// </summary>
    public WorksheetBuilder AddPivotChart(
        string pivotTableName,
        Action<ChartBuilder> configure,
        string fromCell = "F2",
        string toCell = "N16",
        uint formatId = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pivotTableName);
        ArgumentNullException.ThrowIfNull(configure);
        return AddChart(chart =>
        {
            chart.WithPivotSource(pivotTableName, formatId);
            configure(chart);
        }, fromCell, toCell);
    }
}

public sealed partial class WorkbookBuilder
{
    private ExcelCalcPropertiesOptions? _calcProperties;
    private ExcelWorkbookPropertiesOptions? _workbookProperties;
    private ExcelWorkbookViewOptions? _workbookView;
    private List<ExcelNamedCellStyleOptions>? _namedCellStyles;
    private List<ExcelCustomTableStyleOptions>? _customTableStyles;
    private ExcelSmartTagPropertiesOptions? _smartTagProperties;
    private ExcelRichDataStoreOptions? _richDataStore;
    private ExcelXmlMappingsOptions? _xmlMappings;
    private ExcelVolatileDependenciesOptions? _volatileDependencies;
    private byte[]? _thumbnailBytes;

    internal ExcelCalcPropertiesOptions? CalcPropertiesConfig => _calcProperties;
    internal ExcelWorkbookPropertiesOptions? WorkbookPropertiesConfig => _workbookProperties;
    internal ExcelWorkbookViewOptions? WorkbookViewConfig => _workbookView;
    internal IReadOnlyList<ExcelNamedCellStyleOptions> NamedCellStyles =>
        _namedCellStyles ?? (IReadOnlyList<ExcelNamedCellStyleOptions>)Array.Empty<ExcelNamedCellStyleOptions>();
    internal IReadOnlyList<ExcelCustomTableStyleOptions> CustomTableStyles =>
        _customTableStyles ?? (IReadOnlyList<ExcelCustomTableStyleOptions>)Array.Empty<ExcelCustomTableStyleOptions>();
    internal ExcelSmartTagPropertiesOptions? SmartTagPropertiesConfig => _smartTagProperties;
    internal ExcelRichDataStoreOptions? RichDataStoreConfig => _richDataStore;
    internal ExcelXmlMappingsOptions? XmlMappingsConfig => _xmlMappings;
    internal ExcelVolatileDependenciesOptions? VolatileDependenciesConfig => _volatileDependencies;
    internal byte[]? ThumbnailBytesConfig => _thumbnailBytes;

    internal bool HasAdvancedPartsFeatures =>
        _calcProperties is not null ||
        _workbookProperties is not null ||
        _workbookView is not null ||
        (_namedCellStyles is { Count: > 0 }) ||
        (_customTableStyles is { Count: > 0 }) ||
        _smartTagProperties is not null ||
        (_richDataStore is { HasAnyData: true }) ||
        _xmlMappings is not null ||
        _volatileDependencies is not null ||
        (_thumbnailBytes is { Length: > 0 });

    /// <summary>Configures workbook calculation properties (<c>&lt;calcPr&gt;</c>).</summary>
    public WorkbookBuilder WithCalcProperties(Action<ExcelCalcPropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _calcProperties ??= new ExcelCalcPropertiesOptions();
        configure(_calcProperties);
        return this;
    }

    /// <summary>Configures workbook properties (<c>&lt;workbookPr&gt;</c>: <c>date1904</c>, <c>defaultThemeVersion</c>, <c>filterPrivacy</c>, etc.).</summary>
    public WorkbookBuilder WithWorkbookProperties(Action<ExcelWorkbookPropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _workbookProperties ??= new ExcelWorkbookPropertiesOptions();
        configure(_workbookProperties);
        if (_workbookProperties.Date1904)
        {
            UseDate1904(true);
        }
        return this;
    }

    /// <summary>Configures workbook window view settings (<c>&lt;bookViews&gt;&lt;workbookView&gt;</c>).</summary>
    public WorkbookBuilder WithWorkbookView(Action<ExcelWorkbookViewOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _workbookView ??= new ExcelWorkbookViewOptions();
        configure(_workbookView);
        return this;
    }

    /// <summary>Adds a named cell style (<c>&lt;cellStyleXfs&gt;</c> + <c>&lt;cellStyles&gt;</c>) to <c>xl/styles.xml</c>.</summary>
    public WorkbookBuilder AddCellStyle(ExcelNamedCellStyleOptions style)
    {
        ArgumentNullException.ThrowIfNull(style);
        ArgumentException.ThrowIfNullOrWhiteSpace(style.Name);
        (_namedCellStyles ??= new List<ExcelNamedCellStyleOptions>()).Add(style);
        return this;
    }

    /// <summary>Adds a named cell style configured via delegate.</summary>
    public WorkbookBuilder AddCellStyle(string name, Action<ExcelNamedCellStyleOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var opt = new ExcelNamedCellStyleOptions { Name = name.Trim() };
        configure(opt);
        opt.Name = name.Trim();
        return AddCellStyle(opt);
    }

    /// <summary>Adds a custom table / pivot style (<c>&lt;tableStyles&gt;&lt;tableStyle&gt;</c>) to <c>xl/styles.xml</c>.</summary>
    public WorkbookBuilder AddTableStyle(ExcelCustomTableStyleOptions style)
    {
        ArgumentNullException.ThrowIfNull(style);
        ArgumentException.ThrowIfNullOrWhiteSpace(style.Name);
        (_customTableStyles ??= new List<ExcelCustomTableStyleOptions>()).Add(style);
        return this;
    }

    /// <summary>Adds a custom table / pivot style configured via delegate.</summary>
    public WorkbookBuilder AddTableStyle(string name, Action<ExcelCustomTableStyleOptions> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(configure);
        var opt = new ExcelCustomTableStyleOptions { Name = name.Trim() };
        configure(opt);
        opt.Name = name.Trim();
        return AddTableStyle(opt);
    }

    /// <summary>Configures legacy workbook smart tag properties (<c>&lt;smartTagPr&gt;</c> / <c>&lt;smartTagTypes&gt;</c>).</summary>
    public WorkbookBuilder WithSmartTagProperties(Action<ExcelSmartTagPropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _smartTagProperties ??= new ExcelSmartTagPropertiesOptions();
        configure(_smartTagProperties);
        return this;
    }

    /// <summary>Registers a legacy workbook smart tag type (<c>&lt;smartTagTypes&gt;&lt;smartTagType/&gt;</c>).</summary>
    public WorkbookBuilder AddSmartTagType(string namespaceUri, string name, string? url = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(namespaceUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _smartTagProperties ??= new ExcelSmartTagPropertiesOptions();
        _smartTagProperties.Types.Add(new ExcelSmartTagTypeInfo(namespaceUri.Trim(), name.Trim(), url?.Trim()));
        return this;
    }

    /// <summary>Configures workbook Excel Rich Data Types across all seven <c>RdRichValue*</c> XML parts and <c>xl/metadata.xml</c>.</summary>
    public WorkbookBuilder WithRichData(Action<ExcelRichDataStoreOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _richDataStore ??= new ExcelRichDataStoreOptions();
        configure(_richDataStore);
        return this;
    }

    /// <summary>Configures workbook Custom XML Mappings (<c>xl/xmlMaps.xml</c> / <c>CustomXmlMappingsPart</c>).</summary>
    public WorkbookBuilder WithXmlMappings(Action<ExcelXmlMappingsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _xmlMappings ??= new ExcelXmlMappingsOptions();
        configure(_xmlMappings);
        return this;
    }

    /// <summary>Configures workbook volatile dependencies (<c>xl/volatileDependencies.xml</c> / <c>VolatileDependenciesPart</c>).</summary>
    public WorkbookBuilder WithVolatileDependencies(Action<ExcelVolatileDependenciesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        _volatileDependencies ??= new ExcelVolatileDependenciesOptions();
        configure(_volatileDependencies);
        return this;
    }

    /// <summary>Attaches a package thumbnail image (<c>docProps/thumbnail.*</c>) via <c>OoxmlThumbnailCodec</c>.</summary>
    public WorkbookBuilder WithThumbnail(byte[] imageBytes)
    {
        ArgumentNullException.ThrowIfNull(imageBytes);
        if (imageBytes.Length == 0)
            throw new ArgumentException("Thumbnail image bytes cannot be empty.", nameof(imageBytes));
        _thumbnailBytes = imageBytes;
        return this;
    }

    /// <summary>Attaches a package thumbnail image loaded from <paramref name="imagePath"/>.</summary>
    public WorkbookBuilder WithThumbnail(string imagePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        return WithThumbnail(File.ReadAllBytes(imagePath));
    }
}
