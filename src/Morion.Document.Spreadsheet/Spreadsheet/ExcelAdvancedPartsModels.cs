using System;
using System.Collections.Generic;
using Morion.Document.Diagrams;

namespace Morion.Document.Spreadsheet;

#region Remaining Offline Non-Macro Excel Parts Models

/// <summary>
/// Defines an inline XML schema (<c>&lt;Schema&gt;</c>) stored inside <c>xl/xmlMaps.xml</c> (<c>CustomXmlMappingsPart</c>).
/// </summary>
public sealed class ExcelXmlSchemaOptions
{
    /// <summary>Gets or sets the unique schema identifier (<c>Schema/@ID</c>, for example <c>"Schema1"</c>).</summary>
    public string Id { get; set; } = "Schema1";

    /// <summary>Gets or sets an optional schema reference ID (<c>Schema/@SchemaRef</c>).</summary>
    public string? SchemaRef { get; set; }

    /// <summary>Gets or sets an optional target namespace (<c>Schema/@Namespace</c>).</summary>
    public string? Namespace { get; set; }

    /// <summary>Gets or sets the raw XSD schema XML element string (<c>&lt;xs:schema ...&gt;...&lt;/xs:schema&gt;</c>).</summary>
    public string SchemaXml { get; set; } = string.Empty;
}

/// <summary>
/// Defines an XML map (<c>&lt;Map&gt;</c>) stored inside <c>xl/xmlMaps.xml</c> (<c>CustomXmlMappingsPart</c>).
/// </summary>
public sealed class ExcelXmlMapOptions
{
    /// <summary>Gets or sets the positive map ID (<c>Map/@ID</c>, auto-assigned if <c>0</c>).</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the map display name (<c>Map/@Name</c>).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the XML root element name (<c>Map/@RootElement</c>).</summary>
    public string RootElement { get; set; } = string.Empty;

    /// <summary>Gets or sets the backing <see cref="ExcelXmlSchemaOptions.Id"/> (<c>Map/@SchemaID</c>).</summary>
    public string SchemaId { get; set; } = "Schema1";

    /// <summary>Gets or sets whether validation errors are shown on import/export.</summary>
    public bool ShowImportExportValidationErrors { get; set; }

    /// <summary>Gets or sets whether columns auto-fit on refresh (default: <see langword="true"/>).</summary>
    public bool AutoFit { get; set; } = true;

    /// <summary>Gets or sets whether imported rows append instead of overwriting.</summary>
    public bool Append { get; set; }

    /// <summary>Gets or sets whether sort and filter layout is preserved (default: <see langword="true"/>).</summary>
    public bool PreserveSortAutoFilterLayout { get; set; } = true;

    /// <summary>Gets or sets whether cell formatting is preserved (default: <see langword="true"/>).</summary>
    public bool PreserveFormat { get; set; } = true;
}

/// <summary>
/// Configures workbook XML mappings (<c>xl/xmlMaps.xml</c> / <c>CustomXmlMappingsPart</c>).
/// </summary>
public sealed class ExcelXmlMappingsOptions
{
    /// <summary>Gets or sets optional XPath selection namespaces (<c>MapInfo/@SelectionNamespaces</c>).</summary>
    public string SelectionNamespaces { get; set; } = string.Empty;

    /// <summary>Gets the XML schema definitions.</summary>
    public List<ExcelXmlSchemaOptions> Schemas { get; } = new();

    /// <summary>Gets the XML map definitions.</summary>
    public List<ExcelXmlMapOptions> Maps { get; } = new();

    /// <summary>Adds an XSD schema definition to <c>xl/xmlMaps.xml</c>.</summary>
    public ExcelXmlMappingsOptions AddSchema(string id, string schemaXml, string? targetNamespace = null, string? schemaRef = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaXml);
        Schemas.Add(new ExcelXmlSchemaOptions
        {
            Id = id.Trim(),
            SchemaXml = schemaXml,
            Namespace = targetNamespace,
            SchemaRef = schemaRef
        });
        return this;
    }

    /// <summary>Adds an XML map entry bound to <paramref name="schemaId"/>.</summary>
    public ExcelXmlMappingsOptions AddMap(int id, string name, string rootElement, string schemaId = "Schema1")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(rootElement);
        Maps.Add(new ExcelXmlMapOptions
        {
            Id = id,
            Name = name.Trim(),
            RootElement = rootElement.Trim(),
            SchemaId = string.IsNullOrWhiteSpace(schemaId) ? "Schema1" : schemaId.Trim()
        });
        return this;
    }
}

/// <summary>
/// Read model representing parsed <c>xl/xmlMaps.xml</c> (<c>CustomXmlMappingsPart</c>).
/// </summary>
public sealed record ExcelXmlMappingsReadInfo(
    string SelectionNamespaces,
    IReadOnlyList<ExcelXmlSchemaOptions> Schemas,
    IReadOnlyList<ExcelXmlMapOptions> Maps);

/// <summary>
/// Configures a single-cell XML mapping entry (<c>xl/tables/tableSingleCellsN.xml</c> / <c>SingleCellTablePart</c>).
/// </summary>
public sealed class ExcelSingleCellTableEntryOptions
{
    /// <summary>Gets or sets the positive unique entry ID (auto-assigned if <c>0</c>).</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the A1 cell address bound to the XML XPath (for example, <c>"B2"</c>).</summary>
    public string CellRef { get; set; } = string.Empty;

    /// <summary>Gets or sets the connection ID (<c>connectionId</c>, default: <c>0</c>).</summary>
    public int ConnectionId { get; set; }

    /// <summary>Gets or sets the unique field name (<c>xmlCellPr/@uniqueName</c>).</summary>
    public string UniqueName { get; set; } = string.Empty;

    /// <summary>Gets or sets the map ID referencing <c>xl/xmlMaps.xml</c> (<c>xmlPr/@mapId</c>).</summary>
    public int MapId { get; set; } = 1;

    /// <summary>Gets or sets the XPath expression bound to this cell (<c>xmlPr/@xpath</c>).</summary>
    public string XPath { get; set; } = string.Empty;

    /// <summary>Gets or sets the ECMA-376 <c>ST_XmlDataType</c> token (default: <c>"string"</c>).</summary>
    public string XmlDataType { get; set; } = "string";
}

/// <summary>
/// Read model representing a parsed <c>&lt;singleXmlCell&gt;</c> entry from <c>SingleCellTablePart</c>.
/// </summary>
public sealed record ExcelSingleCellTableEntryReadInfo(
    int Id,
    string CellRef,
    int ConnectionId,
    string UniqueName,
    int MapId,
    string XPath,
    string XmlDataType);

/// <summary>
/// Represents a single row or column sort index mapping (<c>xne:row</c> / <c>xne:col</c>) in <c>WorksheetSortMapPart</c>.
/// </summary>
/// <param name="NewVal">1-based target position after sorting.</param>
/// <param name="OldVal">1-based original position before sorting.</param>
public readonly record struct ExcelSortMapEntry(int NewVal, int OldVal);

/// <summary>
/// Configures a worksheet sort map (<c>xl/sortMap*.xml</c> / <c>WorksheetSortMapPart</c>).
/// </summary>
public sealed class ExcelWorksheetSortMapOptions
{
    /// <summary>Gets or sets the A1 range for row sort mappings (<c>xne:rowSortMap/@ref</c>).</summary>
    public string? RowRef { get; set; }

    /// <summary>Gets the ordered row index mappings.</summary>
    public List<ExcelSortMapEntry> RowMappings { get; } = new();

    /// <summary>Gets or sets the A1 range for column sort mappings (<c>xne:colSortMap/@ref</c>).</summary>
    public string? ColumnRef { get; set; }

    /// <summary>Gets the ordered column index mappings.</summary>
    public List<ExcelSortMapEntry> ColumnMappings { get; } = new();

    /// <summary>Adds a row mapping (<paramref name="newRow"/> &lt;- <paramref name="oldRow"/>).</summary>
    public ExcelWorksheetSortMapOptions AddRowMapping(int newRow, int oldRow)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(newRow, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(oldRow, 1);
        RowMappings.Add(new ExcelSortMapEntry(newRow, oldRow));
        return this;
    }

    /// <summary>Adds a column mapping (<paramref name="newCol"/> &lt;- <paramref name="oldCol"/>).</summary>
    public ExcelWorksheetSortMapOptions AddColumnMapping(int newCol, int oldCol)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(newCol, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(oldCol, 1);
        ColumnMappings.Add(new ExcelSortMapEntry(newCol, oldCol));
        return this;
    }
}

/// <summary>
/// Read model representing a parsed <c>WorksheetSortMapPart</c> (<c>xl/sortMap*.xml</c>).
/// </summary>
public sealed record ExcelWorksheetSortMapReadInfo(
    string? RowRef,
    IReadOnlyList<ExcelSortMapEntry> RowMappings,
    string? ColumnRef,
    IReadOnlyList<ExcelSortMapEntry> ColumnMappings);

/// <summary>
/// Volatile dependency kind on <c>&lt;volType type="..."&gt;</c> in <c>xl/volatileDependencies.xml</c>.
/// </summary>
public enum ExcelVolatileDependencyType
{
    /// <summary>Real-time data server dependency (<c>realTimeData</c>).</summary>
    RealTimeData = 0,
    /// <summary>OLAP / cube function dependency (<c>olapFunctions</c>).</summary>
    OlapFunctions = 1
}

/// <summary>
/// Cached topic value type on <c>&lt;tp t="..."&gt;</c> in <c>xl/volatileDependencies.xml</c>.
/// </summary>
public enum ExcelVolatileTopicValueType
{
    /// <summary>Numeric value (<c>n</c>).</summary>
    Number = 0,
    /// <summary>String value (<c>s</c>).</summary>
    String = 1,
    /// <summary>Boolean value (<c>b</c>).</summary>
    Boolean = 2,
    /// <summary>Error value (<c>e</c>).</summary>
    Error = 3
}

/// <summary>
/// Represents a dependent cell reference (<c>&lt;tr r="..." s="..."/&gt;</c>) in <c>xl/volatileDependencies.xml</c>.
/// </summary>
/// <param name="CellRef">A1 cell reference.</param>
/// <param name="SheetId">1-based sheet ID.</param>
public sealed record ExcelVolatileTopicRef(string CellRef, int SheetId);

/// <summary>
/// Configures a volatile dependency topic (<c>&lt;tp&gt;</c>) in <c>xl/volatileDependencies.xml</c>.
/// </summary>
public sealed class ExcelVolatileTopicOptions
{
    /// <summary>Gets or sets the cached value type (<c>tp/@t</c>).</summary>
    public ExcelVolatileTopicValueType ValueType { get; set; } = ExcelVolatileTopicValueType.Number;

    /// <summary>Gets or sets the cached scalar value text (<c>&lt;v&gt;</c>).</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>Gets the ordered subtopic strings (<c>&lt;stp&gt;</c>).</summary>
    public List<string> Subtopics { get; } = new();

    /// <summary>Gets the dependent worksheet cell references (<c>&lt;tr&gt;</c>).</summary>
    public List<ExcelVolatileTopicRef> References { get; } = new();
}

/// <summary>
/// Configures a volatile dependency main server entry (<c>&lt;main first="..."&gt;</c>).
/// </summary>
public sealed class ExcelVolatileMainOptions
{
    /// <summary>Gets or sets the first/primary identifier (<c>main/@first</c>, for example an RTD ProgID).</summary>
    public string First { get; set; } = string.Empty;

    /// <summary>Gets the volatile topics owned by this entry.</summary>
    public List<ExcelVolatileTopicOptions> Topics { get; } = new();
}

/// <summary>
/// Configures a volatile dependency group (<c>&lt;volType&gt;</c>).
/// </summary>
public sealed class ExcelVolatileTypeOptions
{
    /// <summary>Gets or sets the volatile dependency type.</summary>
    public ExcelVolatileDependencyType Type { get; set; } = ExcelVolatileDependencyType.RealTimeData;

    /// <summary>Gets the main server/provider entries.</summary>
    public List<ExcelVolatileMainOptions> Mains { get; } = new();
}

/// <summary>
/// Configures workbook volatile dependencies (<c>xl/volatileDependencies.xml</c> / <c>VolatileDependenciesPart</c>).
/// </summary>
public sealed class ExcelVolatileDependenciesOptions
{
    /// <summary>Gets the volatile dependency type groups.</summary>
    public List<ExcelVolatileTypeOptions> Types { get; } = new();
}

/// <summary>
/// Read model representing parsed <c>xl/volatileDependencies.xml</c> (<c>VolatileDependenciesPart</c>).
/// </summary>
public sealed record ExcelVolatileDependenciesReadInfo(IReadOnlyList<ExcelVolatileTypeOptions> Types);

/// <summary>
/// Configures a single column filter inside an Excel 365 Named Sheet View (<c>xnsv:columnFilter</c>).
/// </summary>
public sealed class ExcelNamedSheetViewColumnFilterOptions
{
    /// <summary>Gets or sets the 0-based column offset within the filter range (<c>colId</c>).</summary>
    public int ColumnId { get; set; }

    /// <summary>Gets or sets the optional uppercase braced GUID (auto-generated deterministically if omitted).</summary>
    public string? Id { get; set; }

    /// <summary>Gets or sets whether the filter dropdown button is hidden.</summary>
    public bool HiddenButton { get; set; }

    /// <summary>Gets or sets whether the filter dropdown button is shown (default: <see langword="true"/>).</summary>
    public bool ShowButton { get; set; } = true;
}

/// <summary>
/// Configures a filter region inside an Excel 365 Named Sheet View (<c>xnsv:nsvFilter</c>).
/// </summary>
public sealed class ExcelNamedSheetViewFilterOptions
{
    /// <summary>Gets or sets the optional uppercase braced GUID (auto-generated deterministically if omitted).</summary>
    public string? FilterId { get; set; }

    /// <summary>Gets or sets the A1 range targeted by this sheet view filter (for example, <c>"A1:D20"</c>).</summary>
    public string? Ref { get; set; }

    /// <summary>Gets or sets an optional Excel Table ID when filtering a table (<c>tableId</c>).</summary>
    public int? TableId { get; set; }

    /// <summary>Gets the per-column filter entries (<c>xnsv:columnFilter</c>).</summary>
    public List<ExcelNamedSheetViewColumnFilterOptions> ColumnFilters { get; } = new();
}

/// <summary>
/// Configures an Excel 365 Named Sheet View (<c>xl/namedSheetViews/namedSheetView*.xml</c> / <c>NamedSheetViewsPart</c>).
/// </summary>
public sealed class ExcelNamedSheetViewOptions
{
    /// <summary>Gets or sets the named sheet view display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional uppercase braced GUID (auto-generated deterministically if omitted).</summary>
    public string? Id { get; set; }

    /// <summary>Gets the filter definitions saved with this named sheet view.</summary>
    public List<ExcelNamedSheetViewFilterOptions> Filters { get; } = new();

    /// <summary>Adds a filter range with optional column IDs to this named sheet view.</summary>
    public ExcelNamedSheetViewOptions AddFilter(string rangeRef, params int[] columnIds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rangeRef);
        var f = new ExcelNamedSheetViewFilterOptions { Ref = SpreadsheetAnalyticsHelper.NormalizeRangeRef(rangeRef) };
        if (columnIds is not null)
        {
            for (int i = 0; i < columnIds.Length; i++)
            {
                f.ColumnFilters.Add(new ExcelNamedSheetViewColumnFilterOptions { ColumnId = Math.Max(0, columnIds[i]) });
            }
        }
        Filters.Add(f);
        return this;
    }
}

/// <summary>
/// Read model representing a parsed Excel 365 Named Sheet View (<c>xnsv:namedSheetView</c>).
/// </summary>
public sealed record ExcelNamedSheetViewReadInfo(
    string Name,
    string Id,
    IReadOnlyList<ExcelNamedSheetViewFilterOptions> Filters);

internal sealed record WorksheetSmartArtModel(
    SmartArtDiagramModel Diagram,
    SpreadsheetDrawingAnchor Anchor,
    string? Name);

/// <summary>
/// Read model representing a parsed SmartArt diagram (<c>dgm:*</c>) hosted on a worksheet drawing part.
/// </summary>
public sealed record ExcelSmartArtReadInfo(
    string Name,
    SmartArtReadDiagram Diagram,
    SpreadsheetDrawingReadItem? AnchorInfo = null);

#endregion
