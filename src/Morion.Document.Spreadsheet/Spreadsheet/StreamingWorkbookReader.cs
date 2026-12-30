using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Morion.Document.Spreadsheet;

/// <summary>
/// Low-memory forward-only SAX-style SpreadsheetML (<c>.xlsx</c> / <c>.xltx</c>) reader.
/// Yields <see cref="SpreadsheetRowData"/> row-by-row over <see cref="XmlReader"/> without loading the worksheet DOM into memory.
/// </summary>
public sealed class StreamingWorkbookReader : IDisposable
{
    private readonly Stream _sourceStream;
    private readonly bool _leaveOpen;
    private readonly WorkbookReader.ZipEntryBudget _budget = new();
    private readonly ZipArchive _archive;
    private readonly Dictionary<string, ZipArchiveEntry> _entryMap;
    private readonly List<(string Name, string PartPath)> _sheets;
    private readonly FrozenDictionary<string, string> _sheetPathsByName;
    private readonly string[] _sharedStrings;
    private readonly string?[] _sharedPhonetics;
    private readonly IReadOnlyList<ExcelRichTextRun>?[] _sharedRichTexts;
    private readonly ExcelStyleLookup _styles;
    private readonly string[] _sheetNames;
    private bool _disposed;

    private StreamingWorkbookReader(Stream sourceStream, bool leaveOpen)
    {
        _sourceStream = sourceStream;
        _leaveOpen = leaveOpen;

        try
        {
            _archive = new ZipArchive(_sourceStream, ZipArchiveMode.Read, leaveOpen: true);
            _entryMap = WorkbookReader.BuildEntryMapAndCheckMacros(_archive, _budget);
            (IsDate1904, _sheets) = WorkbookReader.ResolveWorkbookSheets(_entryMap, _budget);

            var nameMap = new Dictionary<string, string>(_sheets.Count, StringComparer.OrdinalIgnoreCase);
            _sheetNames = new string[_sheets.Count];
            for (int i = 0; i < _sheets.Count; i++)
            {
                _sheetNames[i] = _sheets[i].Name;
                nameMap.TryAdd(_sheets[i].Name, _sheets[i].PartPath);
            }

            _sheetPathsByName = nameMap.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
            if (_entryMap.TryGetValue("xl/sharedStrings.xml", out ZipArchiveEntry? sstEntry))
            {
                (_sharedStrings, _sharedPhonetics, _sharedRichTexts) = WorkbookReader.ParseSharedStringsFull(sstEntry, _budget);
            }
            else
            {
                _sharedStrings = Array.Empty<string>();
                _sharedPhonetics = Array.Empty<string?>();
                _sharedRichTexts = Array.Empty<IReadOnlyList<ExcelRichTextRun>?>();
            }
            _styles = _entryMap.TryGetValue("xl/styles.xml", out ZipArchiveEntry? stylesEntry)
                ? ExcelStyleLookup.Parse(stylesEntry, _budget)
                : ExcelStyleLookup.Empty;
        }
        catch
        {
            _archive?.Dispose();
            if (!_leaveOpen) _sourceStream.Dispose();
            throw;
        }
    }

    /// <summary>Gets the ordered worksheet names present in the workbook.</summary>
    public IReadOnlyList<string> SheetNames => _sheetNames;

    /// <summary>Gets a value indicating whether the workbook uses the 1904 date system.</summary>
    public bool IsDate1904 { get; }

    /// <summary>Opens a streaming workbook reader for the file at <paramref name="path"/>.</summary>
    public static StreamingWorkbookReader Open(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 65536);
        return Open(fs, leaveOpen: false);
    }

    /// <summary>Opens a streaming workbook reader over an in-memory <c>.xlsx</c> byte array.</summary>
    public static StreamingWorkbookReader Open(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        byte[] opcBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);
        var ms = new MemoryStream(opcBytes, writable: false);
        return new StreamingWorkbookReader(ms, leaveOpen: false);
    }

    /// <summary>Opens a streaming workbook reader over a seekable or non-seekable <see cref="Stream"/>.</summary>
    public static StreamingWorkbookReader Open(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Stream unwrapped = WorkbookReader.UnwrapFlatOpcStreamIfNeeded(stream, leaveOpen, out bool ownsUnwrapped);
        return new StreamingWorkbookReader(unwrapped, leaveOpen: !ownsUnwrapped && leaveOpen);
    }

    /// <summary>
    /// Reads only the first row of <paramref name="sheetName"/> and returns its trimmed header labels without scanning the rest of the worksheet.
    /// </summary>
    public IReadOnlyList<string> ReadHeaders(string sheetName)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string partPath = ResolveSheetPartPath(sheetName);
        foreach (SpreadsheetRowData firstRow in StreamRowsFromPart(partPath, hasHeaderRow: false))
        {
            var result = new string[firstRow.Cells.Count];
            for (int i = 0; i < firstRow.Cells.Count; i++) result[i] = firstRow.Cells[i].AsString().Trim();
            return result;
        }

        return Array.Empty<string>();
    }

    /// <summary>
    /// Streams rows from the named worksheet one row at a time using a forward-only <see cref="XmlReader"/>.
    /// When <paramref name="hasHeaderRow"/> is <see langword="true"/>, the first row populates header-based column lookup
    /// on all subsequent yielded rows and is not itself yielded; when <see langword="false"/>, every row is yielded.
    /// </summary>
    public IEnumerable<SpreadsheetRowData> StreamReadRows(string sheetName, bool hasHeaderRow = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string partPath = ResolveSheetPartPath(sheetName);
        return StreamRowsFromPart(partPath, hasHeaderRow);
    }

    /// <summary>
    /// Streams rows from the worksheet at zero-based <paramref name="sheetIndex"/> using a forward-only <see cref="XmlReader"/>.
    /// </summary>
    public IEnumerable<SpreadsheetRowData> StreamReadRows(int sheetIndex, bool hasHeaderRow = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((uint)sheetIndex >= (uint)_sheets.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(sheetIndex), $"Sheet index {sheetIndex} is out of range (sheet count: {_sheets.Count}).");
        }

        return StreamRowsFromPart(_sheets[sheetIndex].PartPath, hasHeaderRow);
    }

    /// <summary>
    /// Streams and maps rows from the named worksheet into strongly typed instances using an AOT-safe zero-reflection mapper delegate.
    /// </summary>
    public IEnumerable<T> StreamReadRows<T>(string sheetName, Func<SpreadsheetRowData, T> mapper, bool hasHeaderRow = true)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        foreach (SpreadsheetRowData row in StreamReadRows(sheetName, hasHeaderRow))
        {
            yield return mapper(row);
        }
    }

    /// <summary>
    /// Streams and maps rows from the worksheet at zero-based <paramref name="sheetIndex"/> using an AOT-safe zero-reflection mapper delegate.
    /// </summary>
    public IEnumerable<T> StreamReadRows<T>(int sheetIndex, Func<SpreadsheetRowData, T> mapper, bool hasHeaderRow = true)
    {
        ArgumentNullException.ThrowIfNull(mapper);
        foreach (SpreadsheetRowData row in StreamReadRows(sheetIndex, hasHeaderRow))
        {
            yield return mapper(row);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _archive.Dispose();
        if (!_leaveOpen) _sourceStream.Dispose();
    }

    private string ResolveSheetPartPath(string sheetName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        FrozenDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> lookup =
            _sheetPathsByName.GetAlternateLookup<ReadOnlySpan<char>>();
        ReadOnlySpan<char> exact = sheetName.AsSpan();
        if (lookup.TryGetValue(exact, out string? partPath))
        {
            return partPath;
        }

        ReadOnlySpan<char> trimmed = exact.Trim();
        if (trimmed.Length != exact.Length && lookup.TryGetValue(trimmed, out partPath))
        {
            return partPath;
        }

        throw new KeyNotFoundException($"Worksheet '{sheetName}' was not found in workbook.");
    }

    private IEnumerable<SpreadsheetRowData> StreamRowsFromPart(string partPath, bool hasHeaderRow)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_entryMap.TryGetValue(partPath, out ZipArchiveEntry? entry))
        {
            yield break;
        }

        using Stream stream = WorkbookReader.OpenBoundedEntryStream(entry, _budget);
        using var reader = XmlReader.Create(stream, WorkbookReader.CreateStreamingXmlReaderSettings());

        int currentRowNum = 0;
        var rowCells = new List<SpreadsheetCellData>(16);
        var inlineBuilder = new StringBuilder(64);
        var sharedFormulas = new Dictionary<int, (int AnchorRow, int AnchorCol, string Formula)>();
        FrozenDictionary<string, int>? headers = null;
        bool consumedHeader = !hasHeaderRow;

        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "row") continue;

            currentRowNum = int.TryParse(reader.GetAttribute("r"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedRow)
                ? parsedRow
                : currentRowNum + 1;

            if (reader.IsEmptyElement) continue;

            rowCells.Clear();
            int rowDepth = reader.Depth;
            int runningCol = 0;

            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == rowDepth && reader.LocalName == "row") break;
                if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "c") continue;

                SpreadsheetCellData cell = WorkbookReader.ReadCellElement(
                    reader, currentRowNum, ref runningCol, _sharedStrings, _styles, IsDate1904,
                    inlineBuilder, sharedFormulas, _sharedPhonetics, _sharedRichTexts);
                rowCells.Add(cell);
            }

            if (rowCells.Count == 0) continue;

            if (!consumedHeader)
            {
                SpreadsheetRowData headerRow = WorkbookReader.BuildRowData(currentRowNum, rowCells);
                headers = WorkbookReader.BuildHeaderMap(headerRow);
                consumedHeader = true;
                continue;
            }

            yield return WorkbookReader.BuildRowData(currentRowNum, rowCells, headers);
        }
    }
}
