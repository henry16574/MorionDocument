using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

#region Workbook-Level Core x:* Models

/// <summary>
/// Calculation mode on <c>xl/workbook.xml</c> <c>&lt;calcPr calcMode="..."/&gt;</c>.
/// </summary>
public enum ExcelCalculationMode
{
    /// <summary>Automatic calculation (<c>auto</c>).</summary>
    Auto = 0,
    /// <summary>Manual calculation (<c>manual</c>).</summary>
    Manual = 1,
    /// <summary>Automatic calculation except data tables (<c>autoNoTable</c>).</summary>
    AutoNoTable = 2
}

/// <summary>
/// Configures workbook calculation properties (<c>&lt;calcPr&gt;</c>).
/// </summary>
public sealed class ExcelCalcPropertiesOptions
{
    /// <summary>Gets or sets the calculation engine identifier (default: <c>191029</c>).</summary>
    public int CalcId { get; set; } = 191029;

    /// <summary>Gets or sets the calculation mode (<c>auto</c>, <c>manual</c>, or <c>autoNoTable</c>).</summary>
    public ExcelCalculationMode CalcMode { get; set; } = ExcelCalculationMode.Auto;

    /// <summary>Gets or sets whether formulas perform a full recalculation when loaded (default: <see langword="true"/>).</summary>
    public bool FullCalcOnLoad { get; set; } = true;

    /// <summary>Gets or sets whether iterative calculation is enabled for circular references (<c>iterate="1"</c>).</summary>
    public bool Iterate { get; set; }

    /// <summary>Gets or sets the maximum number of iterations (<c>iterateCount</c>, default: <c>100</c>).</summary>
    public int? IterateCount { get; set; }

    /// <summary>Gets or sets the maximum convergence change threshold (<c>iterateDelta</c>, default: <c>0.001</c>).</summary>
    public double? IterateDelta { get; set; }

    /// <summary>Gets or sets whether full floating-point precision is used (<c>fullPrecision</c>).</summary>
    public bool? FullPrecision { get; set; }

    /// <summary>Gets or sets whether calculation executes before saving (<c>calcOnSave</c>).</summary>
    public bool? CalcOnSave { get; set; }

    /// <summary>Gets or sets whether every calculation forces a full rebuild (<c>forceFullCalc</c>).</summary>
    public bool? ForceFullCalc { get; set; }
}

/// <summary>
/// Read model representing parsed workbook <c>&lt;calcPr&gt;</c> attributes.
/// </summary>
public sealed record ExcelCalcPropertiesReadInfo(
    int? CalcId,
    ExcelCalculationMode CalcMode,
    bool FullCalcOnLoad,
    bool Iterate,
    int? IterateCount,
    double? IterateDelta,
    bool? FullPrecision = null,
    bool? CalcOnSave = null,
    bool? ForceFullCalc = null);

/// <summary>
/// Configures workbook properties (<c>&lt;workbookPr&gt;</c>).
/// </summary>
public sealed class ExcelWorkbookPropertiesOptions
{
    /// <summary>Gets or sets whether the workbook uses the 1904 date system (<c>date1904="1"</c>).</summary>
    public bool Date1904 { get; set; }

    /// <summary>Gets or sets the default theme version number (<c>defaultThemeVersion</c>, for example <c>166925</c>).</summary>
    public uint? DefaultThemeVersion { get; set; }

    /// <summary>Gets or sets whether personal information is removed on save (<c>filterPrivacy="1"</c>).</summary>
    public bool FilterPrivacy { get; set; }

    /// <summary>Gets or sets whether pictures are automatically compressed (<c>autoCompressPictures</c>).</summary>
    public bool? AutoCompressPictures { get; set; }

    /// <summary>Gets or sets whether backup copies are created on save (<c>backupFile</c>).</summary>
    public bool? BackupFile { get; set; }

    /// <summary>Gets or sets whether compatibility checks run on save (<c>checkCompatibility</c>).</summary>
    public bool? CheckCompatibility { get; set; }

    /// <summary>Gets or sets whether the PivotTable field list is hidden (<c>hidePivotFieldList</c>).</summary>
    public bool? HidePivotFieldList { get; set; }

    /// <summary>Gets or sets whether cached external link values are saved (<c>saveExternalLinkValues</c>).</summary>
    public bool? SaveExternalLinkValues { get; set; }
}

/// <summary>
/// Read model representing parsed workbook <c>&lt;workbookPr&gt;</c> attributes.
/// </summary>
public sealed record ExcelWorkbookPropertiesReadInfo(
    bool Date1904,
    uint? DefaultThemeVersion,
    bool FilterPrivacy,
    bool? AutoCompressPictures = null,
    bool? BackupFile = null,
    bool? CheckCompatibility = null,
    bool? HidePivotFieldList = null,
    bool? SaveExternalLinkValues = null);

/// <summary>
/// Configures workbook window geometry and tab view settings (<c>&lt;bookViews&gt;&lt;workbookView&gt;</c>).
/// </summary>
public sealed class ExcelWorkbookViewOptions
{
    /// <summary>Gets or sets the 0-based active sheet tab index (<c>activeTab</c>).</summary>
    public int? ActiveTab { get; set; }

    /// <summary>Gets or sets the 0-based first visible sheet tab index (<c>firstSheet</c>).</summary>
    public int? FirstSheet { get; set; }

    /// <summary>Gets or sets the window width in twips (<c>windowWidth</c>, default: <c>19200</c>).</summary>
    public int WindowWidth { get; set; } = 19200;

    /// <summary>Gets or sets the window height in twips (<c>windowHeight</c>, default: <c>10800</c>).</summary>
    public int WindowHeight { get; set; } = 10800;

    /// <summary>Gets or sets the window left coordinate in twips (<c>xWindow</c>).</summary>
    public int XWindow { get; set; }

    /// <summary>Gets or sets the window top coordinate in twips (<c>yWindow</c>).</summary>
    public int YWindow { get; set; }

    /// <summary>Gets or sets the ratio of tab bar width to horizontal scroll bar width (<c>tabRatio</c>, <c>0..1000</c>).</summary>
    public int? TabRatio { get; set; }

    /// <summary>Gets or sets whether the horizontal scrollbar is shown (<c>showHorizontalScroll</c>).</summary>
    public bool? ShowHorizontalScroll { get; set; }

    /// <summary>Gets or sets whether the vertical scrollbar is shown (<c>showVerticalScroll</c>).</summary>
    public bool? ShowVerticalScroll { get; set; }

    /// <summary>Gets or sets whether sheet tabs are displayed (<c>showSheetTabs</c>).</summary>
    public bool? ShowSheetTabs { get; set; }

    /// <summary>Gets or sets whether the workbook window starts minimized (<c>minimized</c>).</summary>
    public bool Minimized { get; set; }
}

/// <summary>
/// Read model representing parsed <c>&lt;bookViews&gt;&lt;workbookView&gt;</c> attributes.
/// </summary>
public sealed record ExcelWorkbookViewReadInfo(
    int ActiveTab,
    int FirstSheet,
    int? WindowWidth,
    int? WindowHeight,
    int? XWindow,
    int? YWindow,
    int? TabRatio = null,
    bool ShowHorizontalScroll = true,
    bool ShowVerticalScroll = true,
    bool ShowSheetTabs = true,
    bool Minimized = false);

/// <summary>
/// Represents a legacy Excel smart tag type declaration (<c>&lt;smartTagType&gt;</c>).
/// </summary>
/// <param name="NamespaceUri">XML namespace URI identifying the smart tag schema.</param>
/// <param name="Name">Local name of the smart tag type.</param>
/// <param name="Url">Optional informational URL associated with the smart tag type.</param>
public sealed record ExcelSmartTagTypeInfo(string NamespaceUri, string Name, string? Url = null);

/// <summary>
/// Configures legacy Excel workbook smart tag properties (<c>&lt;smartTagPr&gt;</c> / <c>&lt;smartTagTypes&gt;</c>).
/// Note: ISO/IEC 29500-1 and Open XML SDK 3.x removed these deprecated Office 2007 elements from <c>CT_Workbook</c>;
/// they are only emitted when explicitly configured.
/// </summary>
public sealed class ExcelSmartTagPropertiesOptions
{
    /// <summary>Gets or sets whether smart tags are embedded when saving (<c>embed="1"</c>).</summary>
    public bool Embed { get; set; }

    /// <summary>Gets or sets the smart tag display mode (<c>"all"</c>, <c>"none"</c>, or <c>"noIndicator"</c>).</summary>
    public string? Show { get; set; }

    /// <summary>Gets the registered smart tag type definitions.</summary>
    public List<ExcelSmartTagTypeInfo> Types { get; } = new();
}

/// <summary>
/// Read model representing parsed workbook <c>&lt;smartTagPr&gt;</c> and <c>&lt;smartTagTypes&gt;</c> metadata.
/// </summary>
public sealed record ExcelSmartTagReadInfo(
    bool Embed,
    string? Show,
    IReadOnlyList<ExcelSmartTagTypeInfo> Types);

#endregion

#region Worksheet-Level Core x:* Models

/// <summary>
/// Configures worksheet default dimensions and outline depth (<c>&lt;sheetFormatPr&gt;</c>).
/// </summary>
public sealed class ExcelSheetFormatPropertiesOptions
{
    /// <summary>Gets or sets the default row height in points (<c>defaultRowHeight</c>, default: <c>18.0</c>).</summary>
    public double DefaultRowHeight { get; set; } = 18.0;

    /// <summary>Gets or sets an optional explicit default column width in character units (<c>defaultColWidth</c>).</summary>
    public double? DefaultColWidth { get; set; }

    /// <summary>Gets or sets an optional base column width in characters (<c>baseColWidth</c>).</summary>
    public int? BaseColWidth { get; set; }

    /// <summary>Gets or sets whether <see cref="DefaultRowHeight"/> differs from the standard font height (<c>customHeight="1"</c>).</summary>
    public bool CustomHeight { get; set; }

    /// <summary>Gets or sets whether rows are hidden by default (<c>zeroHeight="1"</c>).</summary>
    public bool ZeroHeight { get; set; }

    /// <summary>Gets or sets an optional explicit maximum row outline level (<c>outlineLevelRow</c>, <c>0..7</c>).</summary>
    public int? OutlineLevelRow { get; set; }

    /// <summary>Gets or sets an optional explicit maximum column outline level (<c>outlineLevelCol</c>, <c>0..7</c>).</summary>
    public int? OutlineLevelCol { get; set; }
}

/// <summary>
/// Read model representing parsed worksheet <c>&lt;sheetFormatPr&gt;</c> attributes.
/// </summary>
public sealed record ExcelSheetFormatPropertiesReadInfo(
    double? DefaultRowHeight,
    double? DefaultColWidth,
    int? BaseColWidth,
    bool CustomHeight,
    bool ZeroHeight,
    int? OutlineLevelRow,
    int? OutlineLevelCol);

/// <summary>
/// Read model representing parsed worksheet <c>&lt;sheetCalcPr&gt;</c>.
/// </summary>
public sealed record ExcelSheetCalcPropertiesReadInfo(bool FullCalcOnLoad);

/// <summary>
/// Configures a worksheet <c>&lt;ignoredErrors&gt;&lt;ignoredError&gt;</c> suppression rule.
/// </summary>
public sealed class ExcelIgnoredErrorOptions
{
    /// <summary>Gets or sets the cell or range reference (<c>sqref</c>, for example <c>"A1:A10"</c>).</summary>
    public string Sqref { get; set; } = string.Empty;

    /// <summary>Gets or sets whether evaluation errors (<c>#DIV/0!</c>, <c>#VALUE!</c>) are ignored (<c>evalError="1"</c>).</summary>
    public bool EvalError { get; set; }

    /// <summary>Gets or sets whether two-digit text year warnings are ignored (<c>twoDigitTextYear="1"</c>).</summary>
    public bool TwoDigitTextYear { get; set; }

    /// <summary>Gets or sets whether numbers stored as text warnings are ignored (<c>numberStoredAsText="1"</c>).</summary>
    public bool NumberStoredAsText { get; set; }

    /// <summary>Gets or sets whether inconsistent formula warnings are ignored (<c>formula="1"</c>).</summary>
    public bool Formula { get; set; }

    /// <summary>Gets or sets whether formulas omitting adjacent cells are ignored (<c>formulaRange="1"</c>).</summary>
    public bool FormulaRange { get; set; }

    /// <summary>Gets or sets whether unlocked formula cell warnings are ignored (<c>unlockedFormula="1"</c>).</summary>
    public bool UnlockedFormula { get; set; }

    /// <summary>Gets or sets whether formulas referencing empty cells are ignored (<c>emptyCellReference="1"</c>).</summary>
    public bool EmptyCellReference { get; set; }

    /// <summary>Gets or sets whether list data validation mismatches are ignored (<c>listDataValidation="1"</c>).</summary>
    public bool ListDataValidation { get; set; }

    /// <summary>Gets or sets whether inconsistent calculated column formulas are ignored (<c>calculatedColumn="1"</c>).</summary>
    public bool CalculatedColumn { get; set; }
}

/// <summary>
/// Read model representing a parsed worksheet <c>&lt;ignoredError&gt;</c>.
/// </summary>
public sealed record ExcelIgnoredErrorReadInfo(
    string Sqref,
    bool EvalError,
    bool TwoDigitTextYear,
    bool NumberStoredAsText,
    bool Formula,
    bool FormulaRange,
    bool UnlockedFormula,
    bool EmptyCellReference,
    bool ListDataValidation,
    bool CalculatedColumn);

/// <summary>
/// Represents a single changing cell entry (<c>&lt;inputCells&gt;</c>) inside a What-If <c>&lt;scenario&gt;</c>.
/// </summary>
/// <param name="CellRef">A1 cell address (for example, <c>"B2"</c>).</param>
/// <param name="Value">Scenario input value text.</param>
/// <param name="NumFmtId">Optional number format index (<c>numFmtId</c>).</param>
/// <param name="Deleted">Whether the cell was deleted (<c>deleted="1"</c>).</param>
/// <param name="Undone">Whether the cell change was undone (<c>undone="1"</c>).</param>
public sealed record ExcelScenarioInputCell(
    string CellRef,
    string Value,
    int? NumFmtId = null,
    bool Deleted = false,
    bool Undone = false);

/// <summary>
/// Configures a worksheet What-If Analysis scenario (<c>&lt;scenarios&gt;&lt;scenario&gt;</c>).
/// </summary>
public sealed class ExcelScenarioOptions
{
    /// <summary>Gets or sets the unique scenario name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets whether changes are prevented when the sheet is protected (default: <see langword="true"/>).</summary>
    public bool Locked { get; set; } = true;

    /// <summary>Gets or sets whether the scenario is hidden in Scenario Manager.</summary>
    public bool Hidden { get; set; }

    /// <summary>Gets or sets the optional author/user name (<c>user</c>).</summary>
    public string? User { get; set; }

    /// <summary>Gets or sets the optional descriptive comment (<c>comment</c>).</summary>
    public string? Comment { get; set; }

    /// <summary>Gets the changing cell entries (<c>&lt;inputCells&gt;</c>) for this scenario.</summary>
    public List<ExcelScenarioInputCell> InputCells { get; } = new();

    /// <summary>Adds a changing input cell value to this scenario.</summary>
    public ExcelScenarioOptions AddInputCell(string cellRef, string value, int? numFmtId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cellRef);
        (int r, int c) = SpreadsheetReferenceHelper.ParseCellRef(cellRef);
        InputCells.Add(new ExcelScenarioInputCell(SpreadsheetReferenceHelper.ToCellRef(r, c), value ?? string.Empty, numFmtId));
        return this;
    }
}

/// <summary>
/// Read model representing a parsed worksheet <c>&lt;scenario&gt;</c>.
/// </summary>
public sealed record ExcelScenarioReadInfo(
    string Name,
    bool Locked,
    bool Hidden,
    string? User,
    string? Comment,
    IReadOnlyList<ExcelScenarioInputCell> InputCells);

/// <summary>
/// Read model representing the parsed worksheet <c>&lt;scenarios&gt;</c> collection.
/// </summary>
public sealed record ExcelScenariosReadInfo(
    int? Current,
    int? Show,
    string? Sqref,
    IReadOnlyList<ExcelScenarioReadInfo> Scenarios);

/// <summary>
/// Configures a worksheet custom view (<c>&lt;customSheetViews&gt;&lt;customSheetView&gt;</c>).
/// </summary>
public sealed class ExcelCustomSheetViewOptions
{
    /// <summary>Gets or sets the optional uppercase braced GUID (auto-generated deterministically if omitted).</summary>
    public string? Guid { get; set; }

    /// <summary>Gets or sets the zoom scale percentage (<c>10..400</c>).</summary>
    public int? Scale { get; set; }

    /// <summary>Gets or sets whether page break lines are displayed.</summary>
    public bool ShowPageBreaks { get; set; }

    /// <summary>Gets or sets whether formulas are displayed instead of values.</summary>
    public bool ShowFormulas { get; set; }

    /// <summary>Gets or sets whether gridlines are displayed (default: <see langword="true"/>).</summary>
    public bool ShowGridLines { get; set; } = true;

    /// <summary>Gets or sets whether row and column headers are displayed (default: <see langword="true"/>).</summary>
    public bool ShowRowCol { get; set; } = true;

    /// <summary>Gets or sets whether outline symbols are displayed (default: <see langword="true"/>).</summary>
    public bool OutlineSymbols { get; set; } = true;

    /// <summary>Gets or sets whether zero values are displayed (default: <see langword="true"/>).</summary>
    public bool ZeroValues { get; set; } = true;

    /// <summary>Gets or sets whether fit-to-page scaling is enabled.</summary>
    public bool FitToPage { get; set; }

    /// <summary>Gets or sets whether the view saves print area settings.</summary>
    public bool PrintArea { get; set; }

    /// <summary>Gets or sets whether AutoFilter settings are included.</summary>
    public bool Filter { get; set; }

    /// <summary>Gets or sets whether AutoFilter dropdown arrows are shown.</summary>
    public bool ShowAutoFilter { get; set; }

    /// <summary>Gets or sets whether hidden rows are preserved in this view.</summary>
    public bool HiddenRows { get; set; }

    /// <summary>Gets or sets whether hidden columns are preserved in this view.</summary>
    public bool HiddenColumns { get; set; }

    /// <summary>Gets or sets the view mode (<c>"normal"</c>, <c>"pageBreakPreview"</c>, or <c>"pageLayout"</c>).</summary>
    public string? View { get; set; }

    /// <summary>Gets or sets the top-left visible cell reference (for example, <c>"A1"</c>).</summary>
    public string? TopLeftCell { get; set; }
}

/// <summary>
/// Read model representing a parsed worksheet <c>&lt;customSheetView&gt;</c>.
/// </summary>
public sealed record ExcelCustomSheetViewReadInfo(
    string Guid,
    int? Scale,
    bool ShowPageBreaks,
    bool ShowFormulas,
    bool ShowGridLines,
    bool ShowRowCol,
    bool OutlineSymbols,
    bool ZeroValues,
    bool FitToPage,
    bool PrintArea,
    bool Filter,
    bool ShowAutoFilter,
    bool HiddenRows,
    bool HiddenColumns,
    string? View,
    string? TopLeftCell);

/// <summary>
/// Aggregation functions supported on <c>&lt;dataConsolidate function="..."&gt;</c>.
/// </summary>
public enum ExcelDataConsolidateFunction
{
    /// <summary>Sum (<c>sum</c>).</summary>
    Sum = 0,
    /// <summary>Average (<c>average</c>).</summary>
    Average = 1,
    /// <summary>Count (<c>count</c>).</summary>
    Count = 2,
    /// <summary>Count numbers (<c>countNums</c>).</summary>
    CountNums = 3,
    /// <summary>Maximum (<c>max</c>).</summary>
    Max = 4,
    /// <summary>Minimum (<c>min</c>).</summary>
    Min = 5,
    /// <summary>Product (<c>product</c>).</summary>
    Product = 6,
    /// <summary>Sample standard deviation (<c>stdDev</c>).</summary>
    StdDev = 7,
    /// <summary>Population standard deviation (<c>stdDevp</c>).</summary>
    StdDevp = 8,
    /// <summary>Sample variance (<c>var</c>).</summary>
    Var = 9,
    /// <summary>Population variance (<c>varp</c>).</summary>
    Varp = 10
}

/// <summary>
/// Represents a single source range reference (<c>&lt;dataRef&gt;</c>) inside <c>&lt;dataConsolidate&gt;</c>.
/// </summary>
/// <param name="Ref">Cell range reference (for example, <c>"A1:C10"</c>).</param>
/// <param name="Sheet">Optional worksheet name.</param>
/// <param name="Name">Optional defined name reference.</param>
public sealed record ExcelDataConsolidateRef(string? Ref, string? Sheet = null, string? Name = null);

/// <summary>
/// Configures worksheet data consolidation (<c>&lt;dataConsolidate&gt;&lt;dataRefs&gt;&lt;dataRef/&gt;</c>).
/// </summary>
public sealed class ExcelDataConsolidateOptions
{
    /// <summary>Gets or sets the consolidation aggregation function (default: <see cref="ExcelDataConsolidateFunction.Sum"/>).</summary>
    public ExcelDataConsolidateFunction Function { get; set; } = ExcelDataConsolidateFunction.Sum;

    /// <summary>Gets or sets whether left column labels are matched (<c>leftLabels="1"</c>).</summary>
    public bool LeftLabels { get; set; }

    /// <summary>Gets or sets whether top row labels are matched (<c>topLabels="1"</c>).</summary>
    public bool TopLabels { get; set; }

    /// <summary>Gets or sets whether formulas link back to source data (<c>link="1"</c>).</summary>
    public bool Link { get; set; }

    /// <summary>Gets the ordered consolidation source references.</summary>
    public List<ExcelDataConsolidateRef> References { get; } = new();

    /// <summary>Adds a source range reference to consolidate.</summary>
    public ExcelDataConsolidateOptions AddReference(string rangeRef, string? sheetName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rangeRef);
        References.Add(new ExcelDataConsolidateRef(SpreadsheetAnalyticsHelper.NormalizeRangeRef(rangeRef), sheetName?.Trim()));
        return this;
    }
}

/// <summary>
/// Read model representing a parsed worksheet <c>&lt;dataConsolidate&gt;</c>.
/// </summary>
public sealed record ExcelDataConsolidateReadInfo(
    ExcelDataConsolidateFunction Function,
    bool LeftLabels,
    bool TopLabels,
    bool Link,
    IReadOnlyList<ExcelDataConsolidateRef> References);

/// <summary>
/// Phonetic guide display script type on <c>&lt;phoneticPr type="..."&gt;</c>.
/// </summary>
public enum ExcelPhoneticType
{
    /// <summary>Full-width Katakana (<c>fullwidthKatakana</c>).</summary>
    FullWidthKatakana = 0,
    /// <summary>Half-width Katakana (<c>halfwidthKatakana</c>).</summary>
    HalfWidthKatakana = 1,
    /// <summary>Hiragana (<c>Hiragana</c>).</summary>
    Hiragana = 2,
    /// <summary>No conversion (<c>noConversion</c>).</summary>
    NoConversion = 3
}

/// <summary>
/// Phonetic guide alignment on <c>&lt;phoneticPr alignment="..."&gt;</c>.
/// </summary>
public enum ExcelPhoneticAlignment
{
    /// <summary>No explicit alignment (<c>noControl</c>).</summary>
    NoControl = 0,
    /// <summary>Left aligned (<c>left</c>).</summary>
    Left = 1,
    /// <summary>Center aligned (<c>center</c>).</summary>
    Center = 2,
    /// <summary>Distributed (<c>distributed</c>).</summary>
    Distributed = 3
}

/// <summary>
/// Configures worksheet phonetic properties (<c>&lt;phoneticPr&gt;</c>).
/// </summary>
public sealed class ExcelPhoneticPropertiesOptions
{
    /// <summary>Gets or sets the 0-based font index in <c>xl/styles.xml</c> (<c>fontId</c>).</summary>
    public int FontId { get; set; }

    /// <summary>Gets or sets the phonetic character type.</summary>
    public ExcelPhoneticType Type { get; set; } = ExcelPhoneticType.FullWidthKatakana;

    /// <summary>Gets or sets the phonetic text alignment.</summary>
    public ExcelPhoneticAlignment Alignment { get; set; } = ExcelPhoneticAlignment.Left;
}

/// <summary>
/// Read model representing parsed worksheet <c>&lt;phoneticPr&gt;</c>.
/// </summary>
public sealed record ExcelPhoneticPropertiesReadInfo(
    int FontId,
    ExcelPhoneticType Type,
    ExcelPhoneticAlignment Alignment);

/// <summary>
/// Display aspect for an embedded worksheet OLE object (<c>oleObject/@dvAspect</c>).
/// </summary>
public enum ExcelOleObjectAspect
{
    /// <summary>Render embedded object content (<c>DVASPECT_CONTENT</c>).</summary>
    Content = 0,
    /// <summary>Render embedded object as an icon (<c>DVASPECT_ICON</c>).</summary>
    Icon = 1
}

/// <summary>
/// Update mode for an embedded worksheet OLE object (<c>oleObject/@oleUpdate</c>).
/// </summary>
public enum ExcelOleObjectUpdate
{
    /// <summary>Update automatically (<c>OLEUPDATE_ALWAYS</c>).</summary>
    Always = 0,
    /// <summary>Update only on explicit call (<c>OLEUPDATE_ONCALL</c>).</summary>
    OnCall = 1
}

/// <summary>
/// Configures an offline embedded OLE object (<c>&lt;oleObjects&gt;&lt;oleObject&gt;</c> + <c>EmbeddedObjectPart</c>) on a worksheet.
/// </summary>
public sealed class ExcelOleObjectOptions
{
    /// <summary>Gets or sets the COM ProgID string (for example, <c>"Package"</c> or <c>"AcroExch.Document.DC"</c>).</summary>
    public string ProgId { get; set; } = "Package";

    /// <summary>Gets or sets the raw embedded binary payload bytes stored in <c>xl/embeddings/oleObjectN.bin</c>.</summary>
    public byte[] PayloadBytes { get; set; } = Array.Empty<byte>();

    /// <summary>Gets or sets the OPC content type for the binary payload (default: <c>application/vnd.openxmlformats-officedocument.oleObject</c>).</summary>
    public string ContentType { get; set; } = "application/vnd.openxmlformats-officedocument.oleObject";

    /// <summary>Gets or sets the positive shape ID (<c>shapeId</c>, auto-assigned if <c>0</c>).</summary>
    public uint ShapeId { get; set; }

    /// <summary>Gets or sets the visual display aspect (default: <see cref="ExcelOleObjectAspect.Content"/>).</summary>
    public ExcelOleObjectAspect Aspect { get; set; } = ExcelOleObjectAspect.Content;

    /// <summary>Gets or sets the OLE update policy (default: <see cref="ExcelOleObjectUpdate.OnCall"/>).</summary>
    public ExcelOleObjectUpdate Update { get; set; } = ExcelOleObjectUpdate.OnCall;

    /// <summary>Gets or sets whether the OLE server loads automatically (<c>autoLoad="1"</c>).</summary>
    public bool AutoLoad { get; set; }

    /// <summary>Gets or sets an optional link reference (<c>link</c>).</summary>
    public string? Link { get; set; }

    /// <summary>Gets or sets optional alternative text emitted on <c>&lt;objectPr altText="..."/&gt;</c>.</summary>
    public string? AltText { get; set; }
}

/// <summary>
/// Read model representing a parsed worksheet <c>&lt;oleObject&gt;</c> and its embedded payload bytes.
/// </summary>
public sealed class ExcelOleObjectReadInfo
{
    /// <summary>Gets the COM ProgID (<c>oleObject/@progId</c>).</summary>
    public string ProgId { get; init; } = string.Empty;

    /// <summary>Gets the shape identifier (<c>oleObject/@shapeId</c>).</summary>
    public uint ShapeId { get; init; }

    /// <summary>Gets the display aspect.</summary>
    public ExcelOleObjectAspect Aspect { get; init; }

    /// <summary>Gets the optional update policy.</summary>
    public ExcelOleObjectUpdate? Update { get; init; }

    /// <summary>Gets a value indicating whether <c>autoLoad</c> is enabled.</summary>
    public bool AutoLoad { get; init; }

    /// <summary>Gets the optional link expression.</summary>
    public string? Link { get; init; }

    /// <summary>Gets the optional alt text from <c>&lt;objectPr&gt;</c>.</summary>
    public string? AltText { get; init; }

    /// <summary>Gets the resolved OPC part path of the embedded binary payload, when present.</summary>
    public string? PartPath { get; init; }

    /// <summary>Gets the raw embedded binary payload bytes, when present.</summary>
    public byte[]? PayloadBytes { get; init; }
}

#endregion
