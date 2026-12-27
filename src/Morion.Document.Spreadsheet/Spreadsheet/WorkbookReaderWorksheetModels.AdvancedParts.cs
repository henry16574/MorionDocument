using System.Collections.Generic;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

public sealed partial class WorksheetReadData
{
    /// <summary>Gets the worksheet tab color hex (<c>sheetPr/tabColor/@rgb</c>), if configured.</summary>
    public string? TabColorHex { get; }

    /// <summary>Gets whether outline summary rows appear below detail rows (<c>outlinePr/@summaryBelow</c>), when <c>&lt;outlinePr&gt;</c> is present.</summary>
    public bool? OutlineSummaryBelow { get; }

    /// <summary>Gets whether outline summary columns appear to the right of detail columns (<c>outlinePr/@summaryRight</c>), when <c>&lt;outlinePr&gt;</c> is present.</summary>
    public bool? OutlineSummaryRight { get; }

    /// <summary>Gets a value indicating whether fit-to-page scaling is enabled on <c>sheetPr/pageSetUpPr/@fitToPage</c>.</summary>
    public bool FitToPage { get; }

    /// <summary>Gets parsed default row/column dimensions and outline depth (<c>&lt;sheetFormatPr&gt;</c>), if present.</summary>
    public ExcelSheetFormatPropertiesReadInfo? SheetFormatProperties { get; }

    /// <summary>Gets parsed worksheet calculation properties (<c>&lt;sheetCalcPr&gt;</c>), if present.</summary>
    public ExcelSheetCalcPropertiesReadInfo? SheetCalcProperties { get; }

    /// <summary>Gets parsed ignored error suppression rules (<c>&lt;ignoredErrors&gt;&lt;ignoredError&gt;</c>).</summary>
    public IReadOnlyList<ExcelIgnoredErrorReadInfo> IgnoredErrors { get; }

    /// <summary>Gets parsed What-If Analysis scenarios (<c>&lt;scenarios&gt;</c>), if present.</summary>
    public ExcelScenariosReadInfo? Scenarios { get; }

    /// <summary>Gets parsed worksheet custom views (<c>&lt;customSheetViews&gt;&lt;customSheetView&gt;</c>).</summary>
    public IReadOnlyList<ExcelCustomSheetViewReadInfo> CustomSheetViews { get; }

    /// <summary>Gets parsed data consolidation metadata (<c>&lt;dataConsolidate&gt;</c>), if present.</summary>
    public ExcelDataConsolidateReadInfo? DataConsolidate { get; }

    /// <summary>Gets parsed worksheet phonetic guide settings (<c>&lt;phoneticPr&gt;</c>), if present.</summary>
    public ExcelPhoneticPropertiesReadInfo? PhoneticProperties { get; }

    /// <summary>Gets parsed Watch Window cell addresses (<c>&lt;cellWatches&gt;&lt;cellWatch&gt;</c>).</summary>
    public IReadOnlyList<string> CellWatches { get; }

    /// <summary>Gets parsed embedded OLE objects (<c>&lt;oleObjects&gt;&lt;oleObject&gt;</c> + <c>EmbeddedObjectPart</c>).</summary>
    public IReadOnlyList<ExcelOleObjectReadInfo> OleObjects { get; }

    /// <summary>Gets parsed single-cell XML table bindings (<c>xl/tables/tableSingleCells*.xml</c>).</summary>
    public IReadOnlyList<ExcelSingleCellTableEntryReadInfo> SingleCellTables { get; }

    /// <summary>Gets parsed worksheet sort map (<c>xl/sortMap*.xml</c>), if present.</summary>
    public ExcelWorksheetSortMapReadInfo? SortMap { get; }

    /// <summary>Gets parsed Excel 365 Named Sheet Views (<c>xl/namedSheetViews/namedSheetView*.xml</c>).</summary>
    public IReadOnlyList<ExcelNamedSheetViewReadInfo> NamedSheetViews { get; }

    /// <summary>Gets raw binary printer settings payload bytes (<c>xl/printerSettings/printerSettings*.bin</c>), when linked.</summary>
    public byte[]? PrinterSettingsBytes { get; }

    /// <summary>Gets parsed SmartArt diagrams (<c>dgm:*</c>) hosted on this worksheet's drawing part.</summary>
    public IReadOnlyList<ExcelSmartArtReadInfo> SmartArtDiagrams { get; }

    /// <summary>Gets chart user shapes (<c>cdr:userShapes</c> / <c>ChartDrawingPart</c>) linked from standard charts on this worksheet.</summary>
    public IReadOnlyList<ChartUserShapeModel> ChartUserShapes { get; }

    /// <summary>Gets the worksheet background image bytes (<c>&lt;picture r:id="..."/&gt;</c>), when present.</summary>
    public byte[]? BackgroundImageBytes { get; }

    /// <summary>Gets A1 addresses of cells bound to dynamic array cell metadata (<c>XLDAPR</c> via <c>c/@cm</c>).</summary>
    public IReadOnlyList<string> DynamicArrayCells { get; }

    /// <summary>Gets A1 cell addresses mapped to their 0-based Rich Value record index (resolved via <c>c/@vm</c> and <c>xl/metadata.xml</c>).</summary>
    public IReadOnlyDictionary<string, int> RichValueCells { get; }
}

public sealed partial class WorkbookReadData
{
    /// <summary>Gets parsed workbook Rich Data Types store across all <c>xl/richData/*</c> parts, when present.</summary>
    public ExcelRichDataReadInfo? RichData { get; }

    /// <summary>Gets parsed workbook Custom XML Mappings (<c>xl/xmlMaps.xml</c>), when present.</summary>
    public ExcelXmlMappingsReadInfo? XmlMaps { get; }

    /// <summary>Gets parsed workbook volatile dependencies (<c>xl/volatileDependencies.xml</c>), when present.</summary>
    public ExcelVolatileDependenciesReadInfo? VolatileDependencies { get; }

    /// <summary>Gets the workbook package thumbnail image bytes (<c>docProps/thumbnail.*</c>), when present.</summary>
    public byte[]? ThumbnailBytes { get; }

    /// <summary>Gets parsed workbook calculation properties (<c>&lt;calcPr&gt;</c>), when present.</summary>
    public ExcelCalcPropertiesReadInfo? CalcProperties { get; }

    /// <summary>Gets parsed workbook properties (<c>&lt;workbookPr&gt;</c>), when present.</summary>
    public ExcelWorkbookPropertiesReadInfo? WorkbookProperties { get; }

    /// <summary>Gets parsed primary workbook window view settings (<c>&lt;bookViews&gt;&lt;workbookView&gt;</c>), when present.</summary>
    public ExcelWorkbookViewReadInfo? WorkbookView { get; }

    /// <summary>Gets parsed legacy workbook smart tag properties and types (<c>&lt;smartTagPr&gt;</c>/<c>&lt;smartTagTypes&gt;</c>), when present.</summary>
    public ExcelSmartTagReadInfo? SmartTags { get; }

    /// <summary>Gets named cell styles parsed from <c>xl/styles.xml</c> <c>&lt;cellStyles&gt;</c>.</summary>
    public IReadOnlyList<ExcelNamedCellStyleReadInfo> NamedCellStyles { get; }

    /// <summary>Gets custom table styles parsed from <c>xl/styles.xml</c> <c>&lt;tableStyles&gt;</c>.</summary>
    public IReadOnlyList<ExcelCustomTableStyleReadInfo> CustomTableStyles { get; }

    /// <summary>Gets the workbook default table style name (<c>tableStyles/@defaultTableStyle</c>), when present.</summary>
    public string? DefaultTableStyle { get; }

    /// <summary>Gets the workbook default PivotTable style name (<c>tableStyles/@defaultPivotStyle</c>), when present.</summary>
    public string? DefaultPivotStyle { get; }
}
