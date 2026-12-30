using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Configuration options for <see cref="StreamingWorkbookWriter"/>.
/// </summary>
public sealed partial class StreamingWorkbookOptions
{
    /// <summary>Gets or sets the default worksheet font name (default: <c>"Calibri"</c>).</summary>
    public string DefaultFontName { get; init; } = "Calibri";

    /// <summary>Gets or sets the default worksheet font size in points (default: <c>11.0</c>).</summary>
    public double DefaultFontSizePt { get; init; } = 11.0;

    /// <summary>Gets or sets whether header rows written via <see cref="StreamingWorkbookWriter.BeginSheet(string, ReadOnlySpan{string})"/> receive bold accent styling.</summary>
    public bool StyleHeaderRow { get; init; } = true;

    /// <summary>Gets or sets the header background RGB hex color (default: <see cref="DocumentFluentPalette.BrandPrimary"/>).</summary>
    public string HeaderFillHex { get; init; } = DocumentFluentPalette.BrandPrimary;

    /// <summary>Gets or sets the header font RGB hex color (default: <see cref="DocumentFluentPalette.TextOnBrand"/>).</summary>
    public string HeaderFontColorHex { get; init; } = DocumentFluentPalette.TextOnBrand;

    /// <summary>Gets or sets the Excel number format code applied to date cells (default: <c>"yyyy-mm-dd"</c>).</summary>
    public string DateFormatCode { get; init; } = "yyyy-mm-dd";

    /// <summary>Gets or sets the ZIP compression level for worksheet streams (default: <see cref="CompressionLevel.Fastest"/>).</summary>
    public CompressionLevel CompressionLevel { get; init; } = CompressionLevel.Fastest;

    /// <summary>Gets or sets an optional deterministic UTC timestamp for ZIP entries and document metadata.</summary>
    public DateTime? EntryTimestampUtc { get; init; }

    /// <summary>Gets or sets the optional document title stored in <c>docProps/core.xml</c>.</summary>
    public string? Title { get; init; }

    /// <summary>Gets or sets the optional document author stored in <c>docProps/core.xml</c>.</summary>
    public string? Author { get; init; }
}

/// <summary>
/// Categorizes a zero-boxing value passed to <see cref="StreamingWorkbookWriter.WriteTypedRow(ReadOnlySpan{StreamingCellValue})"/>.
/// </summary>
public enum StreamingCellValueKind
{
    /// <summary>Omitted/blank cell.</summary>
    Empty = 0,

    /// <summary>Inline string cell.</summary>
    Text = 1,

    /// <summary>64-bit integer cell.</summary>
    Int64 = 2,

    /// <summary>Double-precision floating-point cell.</summary>
    Double = 3,

    /// <summary>Decimal numeric cell.</summary>
    Decimal = 4,

    /// <summary>Logical boolean cell.</summary>
    Boolean = 5,

    /// <summary>Date/time cell formatted using the writer's configured date format.</summary>
    Date = 6,

    /// <summary>Formula cell.</summary>
    Formula = 7
}

/// <summary>
/// Zero-boxing value wrapper for high-throughput typed row streaming in <see cref="StreamingWorkbookWriter"/>.
/// </summary>
public readonly struct StreamingCellValue
{
    private readonly long _int64Value;
    private readonly double _doubleValue;
    private readonly decimal _decimalValue;
    private readonly string? _stringValue;
    private readonly DateTime _dateValue;

    private StreamingCellValue(
        StreamingCellValueKind kind,
        long int64Value = 0,
        double doubleValue = 0,
        decimal decimalValue = 0,
        string? stringValue = null,
        DateTime dateValue = default)
    {
        Kind = kind;
        _int64Value = int64Value;
        _doubleValue = doubleValue;
        _decimalValue = decimalValue;
        _stringValue = stringValue;
        _dateValue = dateValue;
    }

    /// <summary>Gets an empty cell value.</summary>
    public static StreamingCellValue Empty => default;

    /// <summary>Gets the cell value kind.</summary>
    public StreamingCellValueKind Kind { get; }

    internal long Int64Value => _int64Value;
    internal double DoubleValue => _doubleValue;
    internal decimal DecimalValue => _decimalValue;
    internal string? StringValue => _stringValue;
    internal DateTime DateValue => _dateValue;
    internal bool BoolValue => _int64Value != 0;

    /// <summary>Creates a text cell value (or empty if <see langword="null"/>).</summary>
    public static StreamingCellValue FromText(string? value) =>
        value is null ? Empty : new StreamingCellValue(StreamingCellValueKind.Text, stringValue: value);

    /// <summary>Creates an integer cell value.</summary>
    public static StreamingCellValue FromInt64(long value) =>
        new(StreamingCellValueKind.Int64, int64Value: value);

    /// <summary>Creates a double-precision numeric cell value.</summary>
    public static StreamingCellValue FromDouble(double value) =>
        new(StreamingCellValueKind.Double, doubleValue: value);

    /// <summary>Creates a decimal numeric cell value.</summary>
    public static StreamingCellValue FromDecimal(decimal value) =>
        new(StreamingCellValueKind.Decimal, decimalValue: value);

    /// <summary>Creates a boolean cell value.</summary>
    public static StreamingCellValue FromBoolean(bool value) =>
        new(StreamingCellValueKind.Boolean, int64Value: value ? 1 : 0);

    /// <summary>Creates a date/time cell value.</summary>
    public static StreamingCellValue FromDate(DateTime value) =>
        new(StreamingCellValueKind.Date, dateValue: value);

    /// <summary>Creates a formula cell value (leading <c>'='</c> is stripped automatically).</summary>
    public static StreamingCellValue FromFormula(string formula)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(formula);
        string cleaned = formula.Trim();
        if (cleaned.StartsWith('=')) cleaned = cleaned[1..].TrimStart();
        return new StreamingCellValue(StreamingCellValueKind.Formula, stringValue: cleaned);
    }

    /// <summary>Implicitly converts a <see cref="string"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(string? value) => FromText(value);

    /// <summary>Implicitly converts an <see cref="int"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(int value) => FromInt64(value);

    /// <summary>Implicitly converts a <see cref="long"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(long value) => FromInt64(value);

    /// <summary>Implicitly converts a <see cref="double"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(double value) => FromDouble(value);

    /// <summary>Implicitly converts a <see cref="float"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(float value) => FromDouble(value);

    /// <summary>Implicitly converts a <see cref="decimal"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(decimal value) => FromDecimal(value);

    /// <summary>Implicitly converts a <see cref="bool"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(bool value) => FromBoolean(value);

    /// <summary>Implicitly converts a <see cref="DateTime"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(DateTime value) => FromDate(value);

    /// <summary>Implicitly converts a <see cref="DateTimeOffset"/> to a UTC <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(DateTimeOffset value) => FromDate(value.UtcDateTime);

    /// <summary>Implicitly converts a <see cref="DateOnly"/> to a <see cref="StreamingCellValue"/>.</summary>
    public static implicit operator StreamingCellValue(DateOnly value) => FromDate(value.ToDateTime(TimeOnly.MinValue));
}

/// <summary>
/// Low-memory forward-only SAX-style SpreadsheetML (<c>.xlsx</c>) writer that streams rows directly
/// through <see cref="XmlWriter"/> onto <see cref="ZipArchiveEntry"/> streams without building an in-memory DOM.
/// </summary>
public sealed partial class StreamingWorkbookWriter : IDisposable
{
    private const string NsSpreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string NsRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string NsPkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string NsContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string NsXml = "http://www.w3.org/XML/1998/namespace";
    private const string NsCoreProps = "http://schemas.openxmlformats.org/package/2006/metadata/core-properties";
    private const string NsDc = "http://purl.org/dc/elements/1.1/";
    private const string NsDcTerms = "http://purl.org/dc/terms/";
    private const string NsXsi = "http://www.w3.org/2001/XMLSchema-instance";
    private const string NsExtProps = "http://schemas.openxmlformats.org/officeDocument/2006/extended-properties";
    private const string NsVt = "http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes";

    private const string RelOfficeDoc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string RelCoreProps = "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    private const string RelExtProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties";
    private const string RelWorksheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string RelStyles = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly SearchValues<char> SpecialXmlChars = BuildSpecialXmlChars();

    private readonly Stream _outputStream;
    private readonly bool _leaveOpen;
    private readonly StreamingWorkbookOptions _options;
    private readonly bool _saveAsTemplate;
    private readonly DateTimeOffset _entryTimestamp;
    private readonly XmlWriterSettings _xmlSettings;
    private readonly ZipArchive _archive;
    private readonly List<(string Name, int SheetIndex)> _sheets = new();
    private readonly HashSet<string> _usedSheetNames = new(StringComparer.OrdinalIgnoreCase);

    private Stream? _activeSheetStream;
    private StreamingSheetUtf8Writer? _activeSheetWriter;
    private int _currentRowNumber;
    private long _totalRowsWritten;
    private bool _finished;
    private bool _archiveDisposed;
    private bool _disposed;

    private StreamingWorkbookWriter(Stream outputStream, bool leaveOpen, StreamingWorkbookOptions options, bool saveAsTemplate)
    {
        _outputStream = outputStream;
        _leaveOpen = leaveOpen;
        _options = options;
        _saveAsTemplate = saveAsTemplate;

        DateTime utc = options.EntryTimestampUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        if (utc.Kind != DateTimeKind.Utc) utc = utc.ToUniversalTime();
        if (utc.Year < 1980) utc = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        _entryTimestamp = new DateTimeOffset(utc, TimeSpan.Zero);

        _xmlSettings = new XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false,
            CheckCharacters = false
        };

        _archive = new ZipArchive(_outputStream, ZipArchiveMode.Create, leaveOpen: true);
    }

    /// <summary>Gets the number of worksheets started in this workbook.</summary>
    public int SheetCount => _sheets.Count;

    /// <summary>Gets the number of rows written to the active worksheet.</summary>
    public int CurrentSheetRowCount => _currentRowNumber;

    /// <summary>Gets the cumulative number of rows written across all worksheets.</summary>
    public long TotalRowsWritten => _totalRowsWritten;

    /// <summary>Gets a value indicating whether <see cref="Finish"/> has already been called.</summary>
    public bool IsFinished => _finished;

    /// <summary>Creates a new forward-only streaming workbook writer targeting <paramref name="outputStream"/>.</summary>
    public static StreamingWorkbookWriter Create(
        Stream outputStream,
        bool leaveOpen = false,
        StreamingWorkbookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(outputStream);
        StreamingWorkbookOptions resolved = options ?? new StreamingWorkbookOptions();
        return new StreamingWorkbookWriter(outputStream, leaveOpen, resolved, resolved.SaveAsTemplate);
    }

    /// <summary>Creates a new forward-only streaming workbook writer targeting a file at <paramref name="outputPath"/>.</summary>
    public static StreamingWorkbookWriter Create(string outputPath, StreamingWorkbookOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);

        string fullPath = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        StreamingWorkbookOptions resolved = options ?? new StreamingWorkbookOptions();
        bool saveAsTemplate = resolved.SaveAsTemplate ||
                              string.Equals(Path.GetExtension(outputPath), ".xltx", StringComparison.OrdinalIgnoreCase);

        var fs = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 65536);
        try
        {
            return new StreamingWorkbookWriter(fs, leaveOpen: false, resolved, saveAsTemplate);
        }
        catch
        {
            fs.Dispose();
            throw;
        }
    }

    /// <summary>Starts a new worksheet without header rows, closing any previously active worksheet.</summary>
    public StreamingWorkbookWriter BeginSheet(string name) => BeginSheetCore(name, sheetOptions: null, ReadOnlySpan<string>.Empty);

    /// <summary>Starts a new worksheet with optional header column labels, closing any previously active worksheet.</summary>
    public StreamingWorkbookWriter BeginSheet(string name, params ReadOnlySpan<string> headers) =>
        BeginSheetCore(name, sheetOptions: null, headers);

    private StreamingWorkbookWriter BeginSheetCore(
        string name,
        StreamingSheetOptions? sheetOptions,
        ReadOnlySpan<string> headers)
    {
        ThrowIfUnavailable();
        CloseActiveSheet();

        int sheetIdx = _sheets.Count + 1;
        string safeName = SpreadsheetReferenceHelper.SanitizeSheetName(name, _usedSheetNames, sheetIdx);
        _sheets.Add((safeName, sheetIdx));
        _currentRowNumber = 0;
        _currentSheetMaxCol = 0;
        _activeSheetOptions = sheetOptions;

        ZipArchiveEntry entry = _archive.CreateEntry($"xl/worksheets/sheet{sheetIdx}.xml", _options.CompressionLevel);
        entry.LastWriteTime = _entryTimestamp;
        _activeSheetStream = entry.Open();
        _activeSheetWriter = new StreamingSheetUtf8Writer(_activeSheetStream, 32768);

        StreamingSheetUtf8Writer w = _activeSheetWriter;
        w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"u8);

        WriteOptionalSheetDimension(w, sheetOptions);
        WriteSheetViewsXml(w, sheetIdx, sheetOptions);

        w.WriteRaw("<sheetFormatPr defaultRowHeight=\"18\"/>"u8);

        WriteOptionalColsXml(w, sheetOptions);

        w.WriteRaw("<sheetData>"u8);

        if (!headers.IsEmpty)
        {
            WriteHeaderRow(headers);
        }

        return this;
    }

    /// <summary>Writes a styled header row to the active worksheet.</summary>
    public StreamingWorkbookWriter WriteHeaderRow(params ReadOnlySpan<string> headers)
    {
        EnsureActiveSheet();
        StreamingSheetUtf8Writer w = _activeSheetWriter!;
        int rowNum = NextRowNumber();
        if (headers.Length > _currentSheetMaxCol) _currentSheetMaxCol = headers.Length;

        w.WriteRaw("<row r=\""u8);
        w.WriteInt32(rowNum);
        w.WriteRaw("\">"u8);
        string? styleAttr = _activeSheetOptions?.HeaderStyleIndex is { } customHdr
            ? ResolveStyleAttr(customHdr)
            : (_options.StyleHeaderRow ? "1" : null);

        for (int i = 0; i < headers.Length; i++)
        {
            WriteInlineStringCell(w, rowNum, i + 1, headers[i] ?? string.Empty, styleAttr);
        }

        w.WriteRaw("</row>"u8);
        return this;
    }

    /// <summary>
    /// Streams a row of auto-typed values (<see cref="string"/>, numeric primitives, <see cref="bool"/>,
    /// <see cref="DateTime"/>, <see cref="DateTimeOffset"/>, <see cref="DateOnly"/>, or <see cref="StreamingCellValue"/>)
    /// directly to the active worksheet XML stream.
    /// </summary>
    public StreamingWorkbookWriter WriteRow(params ReadOnlySpan<object?> values)
    {
        EnsureActiveSheet();
        StreamingSheetUtf8Writer w = _activeSheetWriter!;
        int rowNum = NextRowNumber();
        if (values.Length > _currentSheetMaxCol) _currentSheetMaxCol = values.Length;

        w.WriteRaw("<row r=\""u8);
        w.WriteInt32(rowNum);
        w.WriteRaw("\">"u8);

        for (int i = 0; i < values.Length; i++)
        {
            object? val = values[i];
            if (val is null) continue;

            WriteObjectCell(w, rowNum, i + 1, val);
        }

        w.WriteRaw("</row>"u8);
        return this;
    }

    /// <summary>Streams a row from an arbitrary sequence of auto-typed cell values.</summary>
    public StreamingWorkbookWriter WriteRowValues(IEnumerable<object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        EnsureActiveSheet();
        StreamingSheetUtf8Writer w = _activeSheetWriter!;
        int rowNum = NextRowNumber();

        w.WriteRaw("<row r=\""u8);
        w.WriteInt32(rowNum);
        w.WriteRaw("\">"u8);

        int col = 0;
        foreach (object? val in values)
        {
            col++;
            if (val is null) continue;
            WriteObjectCell(w, rowNum, col, val);
        }

        if (col > _currentSheetMaxCol) _currentSheetMaxCol = col;
        w.WriteRaw("</row>"u8);
        return this;
    }

    /// <summary>
    /// Streams a row of strongly typed <see cref="StreamingCellValue"/> entries with zero value-type boxing.
    /// </summary>
    public StreamingWorkbookWriter WriteTypedRow(params ReadOnlySpan<StreamingCellValue> values)
    {
        EnsureActiveSheet();
        StreamingSheetUtf8Writer w = _activeSheetWriter!;
        int rowNum = NextRowNumber();
        if (values.Length > _currentSheetMaxCol) _currentSheetMaxCol = values.Length;

        w.WriteRaw("<row r=\""u8);
        w.WriteInt32(rowNum);
        w.WriteRaw("\">"u8);

        for (int i = 0; i < values.Length; i++)
        {
            StreamingCellValue val = values[i];
            if (val.Kind == StreamingCellValueKind.Empty) continue;
            WriteTypedCell(w, rowNum, i + 1, val);
        }

        w.WriteRaw("</row>"u8);
        return this;
    }

    /// <summary>
    /// Finalizes the active worksheet and emits all remaining OPC package metadata, styles, workbook,
    /// relationships, and content types into the ZIP archive. Safe to call multiple times.
    /// </summary>
    public void Finish()
    {
        if (_finished || _disposed) return;

        if (_sheets.Count == 0)
        {
            BeginSheet("Sheet1");
        }

        CloseActiveSheet();
        WriteStylesPart();
        if (_hasDynamicArrayFormulas)
        {
            WriteMetadataPart();
        }
        WriteWorkbookPart();
        WriteWorkbookRelsPart();
        WriteCorePropsPart();
        WriteAppPropsPart();
        WriteRootRelsPart();
        WriteContentTypesPart();

        _finished = true;
        _archiveDisposed = true;
        _archive.Dispose();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        try
        {
            if (!_finished) Finish();
        }
        finally
        {
            _disposed = true;
            try
            {
                try
                {
                    _activeSheetWriter?.Dispose();
                }
                finally
                {
                    _activeSheetWriter = null;
                    _activeSheetStream?.Dispose();
                    _activeSheetStream = null;
                }
            }
            finally
            {
                try
                {
                    if (!_archiveDisposed)
                    {
                        _archiveDisposed = true;
                        _archive.Dispose();
                    }
                }
                finally
                {
                    if (!_leaveOpen) _outputStream.Dispose();
                }
            }
        }
    }

    private void ThrowIfUnavailable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished) throw new InvalidOperationException("StreamingWorkbookWriter has already finished.");
    }

    private void EnsureActiveSheet()
    {
        ThrowIfUnavailable();
        if (_activeSheetWriter is null)
        {
            throw new InvalidOperationException("Call BeginSheet before writing rows.");
        }
    }

    private int NextRowNumber()
    {
        _currentRowNumber++;
        _totalRowsWritten++;
        return _currentRowNumber;
    }

}
