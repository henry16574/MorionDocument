using System;
using System.Collections.Generic;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Field value type tag on <c>xlrd:k/@t</c> in <c>xl/richData/rdrichvaluestructure.xml</c>.
/// </summary>
public enum ExcelRichValueKeyType
{
    /// <summary>Double-precision floating-point value (<c>d</c>).</summary>
    Double = 0,
    /// <summary>Signed 32-bit integer value (<c>i</c>).</summary>
    Int32 = 1,
    /// <summary>Boolean value (<c>b</c>).</summary>
    Boolean = 2,
    /// <summary>Excel error value (<c>e</c>).</summary>
    Error = 3,
    /// <summary>String value (<c>s</c>).</summary>
    String = 4,
    /// <summary>0-based reference to another rich value record (<c>r</c>).</summary>
    RichValueRef = 5,
    /// <summary>0-based reference to an array entry in <c>rdarray.xml</c> (<c>a</c>).</summary>
    ArrayRef = 6,
    /// <summary>0-based reference to a supporting property bag in <c>rdsupportingpropertybag.xml</c> (<c>spb</c>).</summary>
    SupportingPropertyBagRef = 7
}

/// <summary>
/// Fallback display value type on <c>xlrd:fb/@t</c> in <c>xl/richData/rdrichvalue.xml</c>.
/// </summary>
public enum ExcelRichValueFallbackType
{
    /// <summary>String fallback (<c>s</c>).</summary>
    String = 0,
    /// <summary>Numeric fallback (<c>n</c>).</summary>
    Number = 1,
    /// <summary>Boolean fallback (<c>b</c>).</summary>
    Boolean = 2,
    /// <summary>Error fallback (<c>e</c>).</summary>
    Error = 3
}

/// <summary>
/// Defines a single typed key (<c>xlrd:k</c>) inside a rich value structure (<c>xlrd:s</c>).
/// </summary>
/// <param name="Name">The key name (for example, <c>"Ticker"</c> or <c>"Price"</c>).</param>
/// <param name="Type">The strongly typed rich value key type.</param>
public sealed record ExcelRichValueKeyDefinition(
    string Name,
    ExcelRichValueKeyType Type = ExcelRichValueKeyType.String);

/// <summary>
/// Defines a rich value structure schema (<c>xlrd:s</c>) inside <c>xl/richData/rdrichvaluestructure.xml</c>.
/// </summary>
public sealed class ExcelRichValueStructureDefinition
{
    /// <summary>Gets or sets the rich value type identifier (<c>xlrd:s/@t</c>, for example <c>"_local"</c> or <c>"_localImage"</c>).</summary>
    public string TypeName { get; set; } = "_local";

    /// <summary>Gets the ordered field key definitions for this structure.</summary>
    public List<ExcelRichValueKeyDefinition> Keys { get; } = new();
}

/// <summary>
/// Represents a single rich value data record (<c>xlrd:rv</c>) in <c>xl/richData/rdrichvalue.xml</c>.
/// </summary>
public sealed class ExcelRichValueRecord
{
    /// <summary>Gets or sets the 0-based structure index (<c>xlrd:rv/@s</c>) referencing <c>rdrichvaluestructure.xml</c>.</summary>
    public int StructureIndex { get; set; }

    /// <summary>Gets or sets the optional fallback display value (<c>xlrd:fb</c>) shown by legacy Excel versions.</summary>
    public string? FallbackValue { get; set; }

    /// <summary>Gets or sets the fallback display value type (<c>xlrd:fb/@t</c>).</summary>
    public ExcelRichValueFallbackType FallbackType { get; set; } = ExcelRichValueFallbackType.String;

    /// <summary>Gets the ordered serialized field values (<c>xlrd:v</c>) corresponding 1-to-1 with the structure's keys.</summary>
    public List<string> Values { get; } = new();
}

/// <summary>
/// Defines a single reserved key flag (<c>xlrd2:flag</c>) inside <c>xl/richData/rdRichValueTypes.xml</c>.
/// </summary>
/// <param name="Name">Flag name (for example, <c>"ExcludeFromCalcComparison"</c>).</param>
/// <param name="Value">Boolean flag value.</param>
public sealed record ExcelRichValueTypeFlag(string Name, bool Value);

/// <summary>
/// Defines reserved key flags (<c>xlrd2:key</c>) for a named key on a rich value type.
/// </summary>
/// <param name="KeyName">The key name receiving flags.</param>
/// <param name="Flags">Ordered flags applied to the key.</param>
public sealed record ExcelRichValueTypeKeyFlags(
    string KeyName,
    IReadOnlyList<ExcelRichValueTypeFlag> Flags);

/// <summary>
/// Defines rich value type metadata (<c>xlrd2:type</c>) in <c>xl/richData/rdRichValueTypes.xml</c>.
/// </summary>
public sealed class ExcelRichValueTypeDefinition
{
    /// <summary>Gets or sets the rich value type name (matching <c>xlrd:s/@t</c>).</summary>
    public string Name { get; set; } = "_local";

    /// <summary>Gets the reserved key flag definitions for this rich value type.</summary>
    public List<ExcelRichValueTypeKeyFlags> KeyFlags { get; } = new();
}

/// <summary>
/// Element value type tag on <c>xlrd2:v/@t</c> inside <c>xl/richData/rdarray.xml</c>.
/// </summary>
public enum ExcelRichArrayValueType
{
    /// <summary>Double value (<c>d</c>).</summary>
    Double = 0,
    /// <summary>Integer value (<c>i</c>).</summary>
    Int32 = 1,
    /// <summary>Boolean value (<c>b</c>).</summary>
    Boolean = 2,
    /// <summary>Error value (<c>e</c>).</summary>
    Error = 3,
    /// <summary>String value (<c>s</c>).</summary>
    String = 4,
    /// <summary>Rich value reference (<c>r</c>).</summary>
    RichValueRef = 5,
    /// <summary>Nested array reference (<c>a</c>).</summary>
    ArrayRef = 6
}

/// <summary>
/// Represents a single typed value element (<c>xlrd2:v</c>) inside an <c>xl/richData/rdarray.xml</c> array.
/// </summary>
/// <param name="Value">Serialized scalar or reference text.</param>
/// <param name="Type">The array element type tag.</param>
public sealed record ExcelRichArrayItem(
    string Value,
    ExcelRichArrayValueType Type = ExcelRichArrayValueType.Double);

/// <summary>
/// Represents a 2D rich data array (<c>xlrd2:a</c>) stored in <c>xl/richData/rdarray.xml</c>.
/// </summary>
public sealed class ExcelRichArrayDefinition
{
    /// <summary>Gets or sets the row count (<c>xlrd2:a/@r</c>).</summary>
    public int Rows { get; set; } = 1;

    /// <summary>Gets or sets the column count (<c>xlrd2:a/@c</c>).</summary>
    public int Columns { get; set; } = 1;

    /// <summary>Gets the ordered array elements (row-major, length <c>Rows * Columns</c>).</summary>
    public List<ExcelRichArrayItem> Items { get; } = new();
}

/// <summary>
/// Key value type tag on <c>xlrd2:k/@t</c> inside <c>xl/richData/rdsupportingpropertybagstructure.xml</c>.
/// </summary>
public enum ExcelSupportingPropertyBagValueType
{
    /// <summary>Double value (<c>d</c>).</summary>
    Double = 0,
    /// <summary>Integer value (<c>i</c>).</summary>
    Int32 = 1,
    /// <summary>Boolean value (<c>b</c>).</summary>
    Boolean = 2,
    /// <summary>String value (<c>s</c>).</summary>
    String = 3,
    /// <summary>Supporting property bag reference (<c>spb</c>).</summary>
    SupportingPropertyBagRef = 4,
    /// <summary>Supporting property bag array reference (<c>spba</c>).</summary>
    SupportingPropertyBagArrayRef = 5
}

/// <summary>
/// Defines a key (<c>xlrd2:k</c>) in a supporting property bag structure (<c>rdsupportingpropertybagstructure.xml</c>).
/// </summary>
/// <param name="Name">Property key name.</param>
/// <param name="Type">Property value type tag.</param>
public sealed record ExcelSupportingPropertyBagKeyDefinition(
    string Name,
    ExcelSupportingPropertyBagValueType Type = ExcelSupportingPropertyBagValueType.String);

/// <summary>
/// Defines a supporting property bag structure (<c>xlrd2:s</c>) in <c>xl/richData/rdsupportingpropertybagstructure.xml</c>.
/// </summary>
public sealed class ExcelSupportingPropertyBagStructureDefinition
{
    /// <summary>Gets the ordered keys belonging to this supporting property bag structure.</summary>
    public List<ExcelSupportingPropertyBagKeyDefinition> Keys { get; } = new();
}

/// <summary>
/// Represents a supporting property bag record (<c>xlrd2:spb</c>) in <c>xl/richData/rdsupportingpropertybag.xml</c>.
/// </summary>
public sealed class ExcelSupportingPropertyBagRecord
{
    /// <summary>Gets or sets the 0-based structure index (<c>xlrd2:spb/@s</c>).</summary>
    public int StructureIndex { get; set; }

    /// <summary>Gets the ordered serialized values (<c>xlrd2:v</c>) matching the structure's keys.</summary>
    public List<string> Values { get; } = new();
}

/// <summary>
/// Property value type tag on <c>xlrd2:rPr/@t</c> in <c>xl/richData/richStyles.xml</c>.
/// </summary>
public enum ExcelRichStylePropertyType
{
    /// <summary>Boolean property (<c>b</c>).</summary>
    Boolean = 0,
    /// <summary>Numeric property (<c>n</c>).</summary>
    Number = 1,
    /// <summary>Integer property (<c>i</c>).</summary>
    Int32 = 2,
    /// <summary>String property (<c>s</c>).</summary>
    String = 3
}

/// <summary>
/// Defines a rich style format property (<c>xlrd2:rPr</c>) inside <c>xl/richData/richStyles.xml</c>.
/// </summary>
/// <param name="Name">Property name (for example, <c>"_Format"</c>).</param>
/// <param name="Type">Property value type tag.</param>
public sealed record ExcelRichStylePropertyDefinition(
    string Name,
    ExcelRichStylePropertyType Type = ExcelRichStylePropertyType.String);

/// <summary>
/// Defines a rich style entry (<c>xlrd2:rSty</c>) and its optional differential formatting (<c>x:dxf</c>) in <c>xl/richData/richStyles.xml</c>.
/// </summary>
public sealed class ExcelRichStyleDefinition
{
    /// <summary>Gets or sets an optional number format code emitted on the companion <c>x:dxf</c>.</summary>
    public string? NumberFormatCode { get; set; }

    /// <summary>Gets or sets an optional fill RGB hex color emitted on the companion <c>x:dxf</c>.</summary>
    public string? FillColorHex { get; set; }

    /// <summary>Gets or sets an optional font RGB hex color emitted on the companion <c>x:dxf</c>.</summary>
    public string? FontColorHex { get; set; }

    /// <summary>Gets or sets whether the companion <c>x:dxf</c> font is bold.</summary>
    public bool Bold { get; set; }

    /// <summary>Gets the ordered rich style property values (<c>(PropertyIndex, Value)</c>) emitted as <c>xlrd2:rpv</c>.</summary>
    public List<(int PropertyIndex, string Value)> PropertyValues { get; } = new();
}

/// <summary>
/// Represents an offline image descriptor stored in <c>xl/richData/rdRichValueWebImage.xml</c> (<c>xlrdwi:webImageSrd</c>)
/// or referenced by rich value records.
/// </summary>
public sealed class ExcelRichImageDefinition
{
    /// <summary>Gets or sets the offline/logical address URI or local identifier for <c>xlrdwi:address</c>.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>Gets or sets an optional secondary URI for <c>xlrdwi:moreImagesAddress</c>.</summary>
    public string? MoreImagesAddress { get; set; }

    /// <summary>Gets or sets optional raw embedded image bytes (PNG/JPEG/GIF/BMP) stored locally under <c>xl/media/</c>.</summary>
    public byte[]? ImageBytes { get; set; }

    /// <summary>Gets or sets optional descriptive alt text for the in-cell image record.</summary>
    public string? AltText { get; set; }
}

/// <summary>
/// Configures workbook-level Excel Rich Data Types across all seven <c>RdRichValue*</c> XML parts
/// (<c>rdrichvalue.xml</c>, <c>rdrichvaluestructure.xml</c>, <c>rdRichValueTypes.xml</c>, <c>rdarray.xml</c>,
/// <c>rdsupportingpropertybag.xml</c>, <c>rdsupportingpropertybagstructure.xml</c>, <c>richStyles.xml</c>)
/// plus optional <c>rdRichValueWebImage.xml</c> and <c>xl/metadata.xml</c> (<c>XLRICHVALUE</c> / <c>xlrd:rvb</c>).
/// </summary>
public sealed class ExcelRichDataStoreOptions
{
    /// <summary>Gets the rich value structure definitions (<c>xl/richData/rdrichvaluestructure.xml</c>).</summary>
    public List<ExcelRichValueStructureDefinition> Structures { get; } = new();

    /// <summary>Gets the rich value data records (<c>xl/richData/rdrichvalue.xml</c>).</summary>
    public List<ExcelRichValueRecord> Records { get; } = new();

    /// <summary>Gets the rich value type metadata entries (<c>xl/richData/rdRichValueTypes.xml</c>).</summary>
    public List<ExcelRichValueTypeDefinition> Types { get; } = new();

    /// <summary>Gets the rich data arrays (<c>xl/richData/rdarray.xml</c>).</summary>
    public List<ExcelRichArrayDefinition> Arrays { get; } = new();

    /// <summary>Gets the supporting property bag structures (<c>xl/richData/rdsupportingpropertybagstructure.xml</c>).</summary>
    public List<ExcelSupportingPropertyBagStructureDefinition> SupportingPropertyBagStructures { get; } = new();

    /// <summary>Gets the supporting property bag records (<c>xl/richData/rdsupportingpropertybag.xml</c>).</summary>
    public List<ExcelSupportingPropertyBagRecord> SupportingPropertyBags { get; } = new();

    /// <summary>Gets the rich style property definitions (<c>xl/richData/richStyles.xml</c> <c>xlrd2:richProperties</c>).</summary>
    public List<ExcelRichStylePropertyDefinition> RichStyleProperties { get; } = new();

    /// <summary>Gets the rich style entries (<c>xl/richData/richStyles.xml</c> <c>xlrd2:richStyles</c>).</summary>
    public List<ExcelRichStyleDefinition> RichStyles { get; } = new();

    /// <summary>Gets optional offline/web image rich data entries (<c>xl/richData/rdRichValueWebImage.xml</c>).</summary>
    public List<ExcelRichImageDefinition> WebImages { get; } = new();

    internal bool HasAnyData =>
        Structures.Count > 0 ||
        Records.Count > 0 ||
        Types.Count > 0 ||
        Arrays.Count > 0 ||
        SupportingPropertyBagStructures.Count > 0 ||
        SupportingPropertyBags.Count > 0 ||
        RichStyleProperties.Count > 0 ||
        RichStyles.Count > 0 ||
        WebImages.Count > 0;

    /// <summary>Adds a rich value structure and returns its 0-based structure index.</summary>
    public int AddStructure(string typeName, params ExcelRichValueKeyDefinition[] keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Length == 0)
            throw new ArgumentException("A rich value structure must define at least one key.", nameof(keys));

        var def = new ExcelRichValueStructureDefinition { TypeName = typeName.Trim() };
        def.Keys.AddRange(keys);
        int idx = Structures.Count;
        Structures.Add(def);
        return idx;
    }

    /// <summary>Adds a rich value record and returns its 1-based value-metadata index (<c>vm</c>) for binding via <see cref="SpreadsheetCellBuilder.WithRichValue(int)"/>.</summary>
    public int AddRecord(
        int structureIndex,
        IReadOnlyList<string> values,
        string? fallbackValue = null,
        ExcelRichValueFallbackType fallbackType = ExcelRichValueFallbackType.String)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(structureIndex);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count == 0)
            throw new ArgumentException("A rich value record must contain at least one value.", nameof(values));

        var rec = new ExcelRichValueRecord
        {
            StructureIndex = structureIndex,
            FallbackValue = fallbackValue,
            FallbackType = fallbackType
        };
        for (int i = 0; i < values.Count; i++) rec.Values.Add(values[i] ?? string.Empty);
        Records.Add(rec);
        return Records.Count; // 1-based vm index
    }

    /// <summary>
    /// Convenience helper that registers a typed key-value structure (and optional type flags) and appends a record,
    /// returning its 1-based value-metadata index (<c>vm</c>) for <see cref="SpreadsheetCellBuilder.WithRichValue(int)"/>.
    /// </summary>
    public int AddKeyValueRecord(
        string typeName,
        IReadOnlyList<(string Key, ExcelRichValueKeyType Type, string Value)> fields,
        string? fallbackValue = null,
        ExcelRichValueFallbackType fallbackType = ExcelRichValueFallbackType.String)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(typeName);
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Count == 0)
            throw new ArgumentException("Fields cannot be empty.", nameof(fields));

        var keys = new ExcelRichValueKeyDefinition[fields.Count];
        var vals = new string[fields.Count];
        for (int i = 0; i < fields.Count; i++)
        {
            keys[i] = new ExcelRichValueKeyDefinition(fields[i].Key, fields[i].Type);
            vals[i] = fields[i].Value;
        }

        int structIdx = AddStructure(typeName, keys);
        return AddRecord(structIdx, vals, fallbackValue, fallbackType);
    }

    /// <summary>Adds a rich value type metadata entry (<c>xl/richData/rdRichValueTypes.xml</c>).</summary>
    public ExcelRichDataStoreOptions AddTypeInfo(string name, params ExcelRichValueTypeKeyFlags[] keyFlags)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var def = new ExcelRichValueTypeDefinition { Name = name.Trim() };
        if (keyFlags is not null) def.KeyFlags.AddRange(keyFlags);
        Types.Add(def);
        return this;
    }

    /// <summary>Adds a 2D array to <c>xl/richData/rdarray.xml</c> and returns its 0-based array index.</summary>
    public int AddArray(int rows, int columns, IReadOnlyList<ExcelRichArrayItem> items)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1);
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
            throw new ArgumentException("Rich array must contain at least one element.", nameof(items));

        var arr = new ExcelRichArrayDefinition { Rows = rows, Columns = columns };
        for (int i = 0; i < items.Count; i++) arr.Items.Add(items[i]);
        int idx = Arrays.Count;
        Arrays.Add(arr);
        return idx;
    }

    /// <summary>Adds a supporting property bag structure and returns its 0-based structure index.</summary>
    public int AddSupportingPropertyBagStructure(params ExcelSupportingPropertyBagKeyDefinition[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Length == 0)
            throw new ArgumentException("Supporting property bag structure must define at least one key.", nameof(keys));

        var s = new ExcelSupportingPropertyBagStructureDefinition();
        s.Keys.AddRange(keys);
        int idx = SupportingPropertyBagStructures.Count;
        SupportingPropertyBagStructures.Add(s);
        return idx;
    }

    /// <summary>Adds a supporting property bag record and returns its 0-based index.</summary>
    public int AddSupportingPropertyBag(int structureIndex, params string[] values)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(structureIndex);
        ArgumentNullException.ThrowIfNull(values);
        if (values.Length == 0)
            throw new ArgumentException("Supporting property bag must contain at least one value.", nameof(values));

        var rec = new ExcelSupportingPropertyBagRecord { StructureIndex = structureIndex };
        rec.Values.AddRange(values);
        int idx = SupportingPropertyBags.Count;
        SupportingPropertyBags.Add(rec);
        return idx;
    }

    /// <summary>Adds a rich style property definition and returns its 0-based property index.</summary>
    public int AddRichStyleProperty(string name, ExcelRichStylePropertyType type = ExcelRichStylePropertyType.String)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        int idx = RichStyleProperties.Count;
        RichStyleProperties.Add(new ExcelRichStylePropertyDefinition(name.Trim(), type));
        return idx;
    }

    /// <summary>Adds a rich style definition and returns its 0-based rich style index.</summary>
    public int AddRichStyle(ExcelRichStyleDefinition style)
    {
        ArgumentNullException.ThrowIfNull(style);
        int idx = RichStyles.Count;
        RichStyles.Add(style);
        return idx;
    }

    /// <summary>
    /// Adds an offline in-cell image rich value record (with optional embedded image bytes stored under <c>xl/media/</c>
    /// and metadata in <c>rdRichValueWebImage.xml</c>), returning its 1-based <c>vm</c> index.
    /// </summary>
    public int AddOfflineImageRecord(string address, byte[]? imageBytes = null, string? altText = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        int imgIdx = WebImages.Count;
        WebImages.Add(new ExcelRichImageDefinition
        {
            Address = address.Trim(),
            ImageBytes = imageBytes,
            AltText = altText
        });

        int spbStructIdx = AddSupportingPropertyBagStructure(
            new ExcelSupportingPropertyBagKeyDefinition("CalcOrigin", ExcelSupportingPropertyBagValueType.Int32));
        int spbIdx = AddSupportingPropertyBag(spbStructIdx, "5");

        var fields = new List<(string Key, ExcelRichValueKeyType Type, string Value)>
        {
            ("_rvRel:LocalImageIdentifier", ExcelRichValueKeyType.Int32, imgIdx.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("CalcOrigin", ExcelRichValueKeyType.Int32, "5"),
            ("Text", ExcelRichValueKeyType.String, altText ?? address.Trim()),
            ("_spb", ExcelRichValueKeyType.SupportingPropertyBagRef, spbIdx.ToString(System.Globalization.CultureInfo.InvariantCulture))
        };

        return AddKeyValueRecord("_localImage", fields, altText ?? address.Trim(), ExcelRichValueFallbackType.String);
    }
}

/// <summary>
/// Read model representing a parsed rich value record joined with its structure's type name and key names.
/// </summary>
public sealed class ExcelRichValueRecordReadInfo
{
    /// <summary>Gets the 0-based rich value index in <c>rdrichvalue.xml</c>.</summary>
    public int Index { get; init; }

    /// <summary>Gets the 0-based structure index (<c>xlrd:rv/@s</c>).</summary>
    public int StructureIndex { get; init; }

    /// <summary>Gets the resolved structure type name (<c>xlrd:s/@t</c>).</summary>
    public string TypeName { get; init; } = string.Empty;

    /// <summary>Gets the optional fallback display value (<c>xlrd:fb</c>).</summary>
    public string? FallbackValue { get; init; }

    /// <summary>Gets the optional fallback value type (<c>xlrd:fb/@t</c>).</summary>
    public string? FallbackType { get; init; }

    /// <summary>Gets the ordered raw field values (<c>xlrd:v</c>).</summary>
    public IReadOnlyList<string> Values { get; init; } = Array.Empty<string>();

    /// <summary>Gets a case-insensitive map of structure key names to their corresponding field values.</summary>
    public IReadOnlyDictionary<string, string> FieldsByName { get; init; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Read model representing a parsed <c>xlrd2:rSty</c> rich style entry from <c>xl/richData/richStyles.xml</c>.
/// </summary>
public sealed record ExcelRichStyleReadInfo(
    int? DxfId,
    string? NumberFormatCode,
    string? FillColorHex,
    string? FontColorHex,
    bool Bold,
    IReadOnlyList<(int PropertyIndex, string Value)> PropertyValues);

/// <summary>
/// Read model representing a parsed <c>xlrdwi:webImageSrd</c> entry from <c>xl/richData/rdRichValueWebImage.xml</c>.
/// </summary>
public sealed record ExcelRichImageReadInfo(
    string? AddressTarget,
    string? MoreImagesAddressTarget,
    string? BlipPartPath,
    byte[]? ImageBytes);

/// <summary>
/// Aggregated read model representing all parsed Excel Rich Data parts (<c>xl/richData/*</c> and <c>xl/metadata.xml</c>).
/// </summary>
public sealed class ExcelRichDataReadInfo
{
    /// <summary>Gets the parsed rich value structures (<c>rdrichvaluestructure.xml</c>).</summary>
    public IReadOnlyList<ExcelRichValueStructureDefinition> Structures { get; init; } = Array.Empty<ExcelRichValueStructureDefinition>();

    /// <summary>Gets the parsed rich value records (<c>rdrichvalue.xml</c>).</summary>
    public IReadOnlyList<ExcelRichValueRecordReadInfo> Records { get; init; } = Array.Empty<ExcelRichValueRecordReadInfo>();

    /// <summary>Gets the parsed rich value type definitions (<c>rdRichValueTypes.xml</c>).</summary>
    public IReadOnlyList<ExcelRichValueTypeDefinition> Types { get; init; } = Array.Empty<ExcelRichValueTypeDefinition>();

    /// <summary>Gets the parsed rich data arrays (<c>rdarray.xml</c>).</summary>
    public IReadOnlyList<ExcelRichArrayDefinition> Arrays { get; init; } = Array.Empty<ExcelRichArrayDefinition>();

    /// <summary>Gets the parsed supporting property bag structures (<c>rdsupportingpropertybagstructure.xml</c>).</summary>
    public IReadOnlyList<ExcelSupportingPropertyBagStructureDefinition> SupportingPropertyBagStructures { get; init; } =
        Array.Empty<ExcelSupportingPropertyBagStructureDefinition>();

    /// <summary>Gets the parsed supporting property bag records (<c>rdsupportingpropertybag.xml</c>).</summary>
    public IReadOnlyList<ExcelSupportingPropertyBagRecord> SupportingPropertyBags { get; init; } =
        Array.Empty<ExcelSupportingPropertyBagRecord>();

    /// <summary>Gets the parsed rich style property definitions (<c>richStyles.xml</c>).</summary>
    public IReadOnlyList<ExcelRichStylePropertyDefinition> RichStyleProperties { get; init; } =
        Array.Empty<ExcelRichStylePropertyDefinition>();

    /// <summary>Gets the parsed rich style entries (<c>richStyles.xml</c>).</summary>
    public IReadOnlyList<ExcelRichStyleReadInfo> RichStyles { get; init; } = Array.Empty<ExcelRichStyleReadInfo>();

    /// <summary>Gets the parsed offline/web image rich data entries (<c>rdRichValueWebImage.xml</c>).</summary>
    public IReadOnlyList<ExcelRichImageReadInfo> WebImages { get; init; } = Array.Empty<ExcelRichImageReadInfo>();

    /// <summary>Gets a mapping from 1-based cell <c>vm</c> index to 0-based rich value index in <see cref="Records"/> (parsed from <c>xl/metadata.xml</c>).</summary>
    public IReadOnlyDictionary<int, int> ValueMetadataToRichValueIndex { get; init; } = new Dictionary<int, int>();
}
