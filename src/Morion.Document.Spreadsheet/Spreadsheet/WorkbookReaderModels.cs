using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Categorizes the resolved data type of a cell read from an Excel worksheet.
/// </summary>
public enum SpreadsheetReadValueType
{
    /// <summary>Cell has no value.</summary>
    Empty = 0,

    /// <summary>Cell holds a text string (from shared strings, inline string, or formula string cache).</summary>
    Text = 1,

    /// <summary>Cell holds an IEEE 754 numeric value.</summary>
    Number = 2,

    /// <summary>Cell holds a boolean value.</summary>
    Boolean = 3,

    /// <summary>Cell holds a date/time value decoded from an Excel serial date or ISO-8601 date cell.</summary>
    Date = 4,

    /// <summary>Cell holds an Excel error code such as <c>#DIV/0!</c> or <c>#N/A</c>.</summary>
    Error = 5
}

/// <summary>
/// Represents OPC core metadata read from <c>docProps/core.xml</c> of an Excel workbook.
/// </summary>
public sealed class WorkbookReadMetadata
{
    /// <summary>
    /// Initializes a new instance of <see cref="WorkbookReadMetadata"/>.
    /// </summary>
    public WorkbookReadMetadata(
        string? title = null,
        string? author = null,
        string? subject = null,
        string? keywords = null,
        string? description = null,
        string? category = null,
        DateTime? createdUtc = null,
        DateTime? modifiedUtc = null)
    {
        Title = title;
        Author = author;
        Subject = subject;
        Keywords = keywords;
        Description = description;
        Category = category;
        CreatedUtc = createdUtc;
        ModifiedUtc = modifiedUtc;
    }

    /// <summary>Gets an empty metadata instance.</summary>
    public static WorkbookReadMetadata Empty { get; } = new();

    /// <summary>Gets the document title.</summary>
    public string? Title { get; }

    /// <summary>Gets the document author/creator.</summary>
    public string? Author { get; }

    /// <summary>Gets the document subject.</summary>
    public string? Subject { get; }

    /// <summary>Gets the document keywords.</summary>
    public string? Keywords { get; }

    /// <summary>Gets the document description.</summary>
    public string? Description { get; }

    /// <summary>Gets the document category.</summary>
    public string? Category { get; }

    /// <summary>Gets the creation timestamp in UTC, if present.</summary>
    public DateTime? CreatedUtc { get; }

    /// <summary>Gets the last modification timestamp in UTC, if present.</summary>
    public DateTime? ModifiedUtc { get; }
}

/// <summary>
/// Represents an immutable, typed cell read from an Excel worksheet.
/// </summary>
public sealed class SpreadsheetCellData
{
    private readonly double? _numericValue;
    private readonly bool? _boolValue;
    private readonly DateTime? _dateValue;
    private readonly bool _isDate1904;
    private string? _address;

    /// <summary>
    /// Initializes a new instance of <see cref="SpreadsheetCellData"/>.
    /// </summary>
    internal SpreadsheetCellData(
        int row1Based,
        int column1Based,
        SpreadsheetReadValueType valueType,
        string? rawValue,
        string? formula = null,
        int? styleIndex = null,
        int? numberFormatId = null,
        string? numberFormatCode = null,
        double? numericValue = null,
        bool? boolValue = null,
        DateTime? dateValue = null,
        bool isDate1904 = false,
        string? phoneticText = null,
        bool isLocked = true,
        string? horizontalAlignment = null,
        string? arrayFormulaRef = null,
        FormulaExpression? preParsedAst = null,
        bool isFormulaHidden = false,
        ExcelCellStyleInfo? style = null,
        IReadOnlyList<ExcelRichTextRun>? richTextRuns = null,
        int? cellMetadataIndex = null,
        int? valueMetadataIndex = null,
        bool isDynamicArray = false,
        int? richValueIndex = null)
    {
        Row1Based = row1Based;
        Column1Based = column1Based;
        ValueType = valueType;
        RawValue = rawValue;
        Formula = formula;
        StyleIndex = styleIndex;
        NumberFormatId = numberFormatId;
        NumberFormatCode = numberFormatCode;
        _numericValue = numericValue;
        _boolValue = boolValue;
        _dateValue = dateValue;
        _isDate1904 = isDate1904;
        PhoneticText = phoneticText;
        IsLocked = isLocked;
        HorizontalAlignment = horizontalAlignment;
        ArrayFormulaRef = arrayFormulaRef;
        PreParsedAst = preParsedAst;
        IsFormulaHidden = isFormulaHidden;
        Style = style;
        RichTextRuns = richTextRuns;
        CellMetadataIndex = cellMetadataIndex;
        ValueMetadataIndex = valueMetadataIndex;
        IsDynamicArray = isDynamicArray;
        RichValueIndex = richValueIndex;
    }

    /// <summary>Gets the 1-based row number.</summary>
    public int Row1Based { get; }

    /// <summary>Gets the 1-based column number.</summary>
    public int Column1Based { get; }

    /// <summary>Gets the A1-style cell address (for example, <c>"B2"</c>).</summary>
    public string Address => _address ??= SpreadsheetReferenceHelper.ToCellRef(Row1Based, Column1Based);

    /// <summary>Gets the resolved data type of this cell.</summary>
    public SpreadsheetReadValueType ValueType { get; }

    /// <summary>Gets the raw string representation of the cell value (resolved text, numeric text, boolean text, or error code).</summary>
    public string? RawValue { get; }

    /// <summary>Gets the cell formula without a leading <c>'='</c>, if present.</summary>
    public string? Formula { get; }

    /// <summary>Gets the zero-based cell style index (<c>s</c> attribute), if present.</summary>
    public int? StyleIndex { get; }

    /// <summary>Gets the resolved number format ID from <c>xl/styles.xml</c>, if present.</summary>
    public int? NumberFormatId { get; }

    /// <summary>Gets the resolved custom number format code from <c>xl/styles.xml</c>, if present.</summary>
    public string? NumberFormatCode { get; }

    /// <summary>Gets optional phonetic (furigana / <c>&lt;rPh&gt;</c>) reading text extracted from shared or inline strings.</summary>
    public string? PhoneticText { get; }

    /// <summary>Gets a value indicating whether cell protection <c>locked</c> is enabled (default <see langword="true"/> per ECMA-376).</summary>
    public bool IsLocked { get; }

    /// <summary>Gets the horizontal alignment token from <c>xl/styles.xml</c> (for example, <c>"left"</c>, <c>"center"</c>, <c>"right"</c>).</summary>
    public string? HorizontalAlignment { get; }

    /// <summary>Gets the ECMA-376 <c>f[@ref]</c> range for an array/spilled formula origin cell (for example, <c>"A1:A3"</c>).</summary>
    public string? ArrayFormulaRef { get; }

    /// <summary>Gets a value indicating whether cell protection <c>hidden</c> is enabled (hiding formulas when sheet protection is active).</summary>
    public bool IsFormulaHidden { get; }

    /// <summary>Gets the resolved full cell style (font, fill, border, alignment, protection, number format) from <c>xl/styles.xml</c>, if present.</summary>
    public ExcelCellStyleInfo? Style { get; }

    /// <summary>Gets formatted rich-text runs (<c>&lt;si&gt;&lt;r&gt;</c> or <c>&lt;is&gt;&lt;r&gt;</c>) when the cell contains rich text, or <see langword="null"/> for plain text.</summary>
    public IReadOnlyList<ExcelRichTextRun>? RichTextRuns { get; }

    /// <summary>Gets the 1-based cell metadata index (<c>c/@cm</c>) referencing <c>xl/metadata.xml</c>, when present.</summary>
    public int? CellMetadataIndex { get; }

    /// <summary>Gets the 1-based value metadata index (<c>c/@vm</c>) referencing <c>xl/metadata.xml</c>, when present.</summary>
    public int? ValueMetadataIndex { get; }

    /// <summary>Gets a value indicating whether this cell's <c>cm</c> metadata points to a dynamic array (<c>XLDAPR</c>) record.</summary>
    public bool IsDynamicArray { get; }

    /// <summary>Gets the 0-based Rich Value record index in <see cref="WorkbookReadData.RichData"/> resolved from <c>c/@vm</c>, when bound.</summary>
    public int? RichValueIndex { get; }

    internal FormulaExpression? PreParsedAst { get; }

    /// <summary>Gets a value indicating whether the cell defines an Excel formula.</summary>
    public bool HasFormula => !string.IsNullOrEmpty(Formula);

    /// <summary>Gets a value indicating whether the cell has no value.</summary>
    public bool IsEmpty => ValueType == SpreadsheetReadValueType.Empty && string.IsNullOrEmpty(RawValue);

    /// <summary>
    /// Creates an empty cell placeholder at the specified 1-based coordinates.
    /// </summary>
    public static SpreadsheetCellData Empty(int row1Based, int column1Based) =>
        new(row1Based, column1Based, SpreadsheetReadValueType.Empty, null);

    /// <summary>
    /// Returns the cell's value formatted as a string using invariant culture.
    /// </summary>
    public string AsString() => ValueType switch
    {
        SpreadsheetReadValueType.Empty => string.Empty,
        SpreadsheetReadValueType.Text => RawValue ?? string.Empty,
        SpreadsheetReadValueType.Error => RawValue ?? string.Empty,
        SpreadsheetReadValueType.Boolean => _boolValue == true ? "TRUE" : "FALSE",
        SpreadsheetReadValueType.Date => _dateValue.HasValue
            ? _dateValue.Value.ToString("O", CultureInfo.InvariantCulture)
            : RawValue ?? string.Empty,
        SpreadsheetReadValueType.Number => !string.IsNullOrEmpty(RawValue)
            ? RawValue
            : (_numericValue?.ToString("G17", CultureInfo.InvariantCulture) ?? string.Empty),
        _ => RawValue ?? string.Empty
    };

    /// <summary>
    /// Attempts to read the cell value as a <see cref="double"/>.
    /// </summary>
    public bool TryGetDouble(out double value)
    {
        if (_numericValue.HasValue)
        {
            value = _numericValue.Value;
            return true;
        }

        if (ValueType == SpreadsheetReadValueType.Date && _dateValue.HasValue)
        {
            value = ExcelDateHelper.ToExcelSerial(_dateValue.Value, _isDate1904);
            return true;
        }

        if (ValueType == SpreadsheetReadValueType.Text && !string.IsNullOrWhiteSpace(RawValue) &&
            double.TryParse(RawValue.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double parsed))
        {
            value = parsed;
            return true;
        }

        value = 0.0;
        return false;
    }

    /// <summary>
    /// Attempts to read the cell value as a <see cref="decimal"/>.
    /// </summary>
    public bool TryGetDecimal(out decimal value)
    {
        if (ValueType is SpreadsheetReadValueType.Number or SpreadsheetReadValueType.Text &&
            !string.IsNullOrWhiteSpace(RawValue) &&
            decimal.TryParse(RawValue.AsSpan().Trim(), NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out decimal direct))
        {
            value = direct;
            return true;
        }

        if (_numericValue.HasValue && !double.IsNaN(_numericValue.Value) && !double.IsInfinity(_numericValue.Value) &&
            _numericValue.Value >= (double)decimal.MinValue && _numericValue.Value <= (double)decimal.MaxValue)
        {
            value = (decimal)_numericValue.Value;
            return true;
        }

        value = 0m;
        return false;
    }

    /// <summary>
    /// Attempts to read the cell value as a 64-bit signed integer.
    /// </summary>
    public bool TryGetInt64(out long value)
    {
        if (ValueType is SpreadsheetReadValueType.Number or SpreadsheetReadValueType.Text &&
            !string.IsNullOrWhiteSpace(RawValue) &&
            long.TryParse(RawValue.AsSpan().Trim(), NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out long direct))
        {
            value = direct;
            return true;
        }

        if (_numericValue.HasValue && !double.IsNaN(_numericValue.Value) && !double.IsInfinity(_numericValue.Value))
        {
            double d = _numericValue.Value;
            if (d >= long.MinValue && d <= long.MaxValue && Math.Truncate(d) == d)
            {
                value = (long)d;
                return true;
            }
        }

        value = 0L;
        return false;
    }

    /// <summary>
    /// Attempts to read the cell value as a 32-bit signed integer.
    /// </summary>
    public bool TryGetInt32(out int value)
    {
        if (TryGetInt64(out long v) && v >= int.MinValue && v <= int.MaxValue)
        {
            value = (int)v;
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// Attempts to read the cell value as a <see cref="bool"/>.
    /// </summary>
    public bool TryGetBoolean(out bool value)
    {
        if (_boolValue.HasValue)
        {
            value = _boolValue.Value;
            return true;
        }

        if (ValueType == SpreadsheetReadValueType.Number && _numericValue.HasValue)
        {
            if (_numericValue.Value == 0.0)
            {
                value = false;
                return true;
            }

            if (_numericValue.Value == 1.0)
            {
                value = true;
                return true;
            }
        }

        if (ValueType == SpreadsheetReadValueType.Text && !string.IsNullOrWhiteSpace(RawValue))
        {
            ReadOnlySpan<char> trimmed = RawValue.AsSpan().Trim();
            if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("1"))
            {
                value = true;
                return true;
            }

            if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase) || trimmed.SequenceEqual("0"))
            {
                value = false;
                return true;
            }
        }

        value = false;
        return false;
    }

    /// <summary>
    /// Attempts to read the cell value as a <see cref="DateTime"/>, automatically decoding Excel serial dates
    /// (with 1900 leap-year adjustment) or ISO-8601 date strings.
    /// </summary>
    public bool TryGetDateTime(out DateTime value)
    {
        if (_dateValue.HasValue)
        {
            value = _dateValue.Value;
            return true;
        }

        if (_numericValue.HasValue && ExcelDateHelper.TryFromExcelSerial(_numericValue.Value, _isDate1904, out DateTime fromSerial))
        {
            value = fromSerial;
            return true;
        }

        if (ValueType == SpreadsheetReadValueType.Text && !string.IsNullOrWhiteSpace(RawValue) &&
            DateTime.TryParse(RawValue.AsSpan().Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime parsed))
        {
            value = parsed;
            return true;
        }

        value = default;
        return false;
    }

    /// <summary>
    /// Returns the cell's strongly typed CLR value (<see cref="string"/>, <see cref="double"/>, <see cref="bool"/>,
    /// <see cref="DateTime"/>, or <see langword="null"/> if empty).
    /// </summary>
    public object? GetValue() => ValueType switch
    {
        SpreadsheetReadValueType.Empty => null,
        SpreadsheetReadValueType.Text => RawValue ?? string.Empty,
        SpreadsheetReadValueType.Error => RawValue ?? string.Empty,
        SpreadsheetReadValueType.Boolean => _boolValue ?? false,
        SpreadsheetReadValueType.Date => _dateValue,
        SpreadsheetReadValueType.Number => _numericValue,
        _ => RawValue
    };

    /// <inheritdoc />
    public override string ToString() => AsString();
}

