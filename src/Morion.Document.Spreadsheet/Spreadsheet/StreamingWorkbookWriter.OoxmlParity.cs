using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml;

namespace Morion.Document.Spreadsheet;

public sealed partial class StreamingWorkbookOptions
{
    /// <summary>Gets or sets whether to emit an Excel template (<c>.xltx</c>) main workbook content type.</summary>
    public bool SaveAsTemplate { get; init; }
}

/// <summary>
/// Declarative cell style registered with <see cref="StreamingWorkbookWriter.RegisterStyle"/> for low-memory styled streaming.
/// </summary>
public sealed record StreamingCellStyle
{
    /// <summary>Gets or sets the optional font family name (defaults to <see cref="StreamingWorkbookOptions.DefaultFontName"/>).</summary>
    public string? FontName { get; init; }

    /// <summary>Gets or sets the optional font size in points (defaults to <see cref="StreamingWorkbookOptions.DefaultFontSizePt"/>).</summary>
    public double? FontSizePt { get; init; }

    /// <summary>Gets or sets whether text is bold.</summary>
    public bool Bold { get; init; }

    /// <summary>Gets or sets whether text is italic.</summary>
    public bool Italic { get; init; }

    /// <summary>Gets or sets whether text is underlined.</summary>
    public bool Underline { get; init; }

    /// <summary>Gets or sets whether text has strikethrough.</summary>
    public bool Strike { get; init; }

    /// <summary>Gets or sets the optional font color hex (RGB or ARGB).</summary>
    public string? FontColorHex { get; init; }

    /// <summary>Gets or sets the optional solid background fill color hex (RGB or ARGB).</summary>
    public string? FillColorHex { get; init; }

    /// <summary>Gets or sets the optional Excel number format code (for example, <c>"#,##0.00"</c> or <c>"yyyy/mm/dd"</c>).</summary>
    public string? NumberFormat { get; init; }

    /// <summary>Gets or sets the optional horizontal alignment.</summary>
    public TextAlignment? HorizontalAlignment { get; init; }

    /// <summary>Gets or sets the optional vertical alignment.</summary>
    public VerticalAlignment? VerticalAlignment { get; init; }

    /// <summary>Gets or sets whether cell text wraps across multiple lines.</summary>
    public bool WrapText { get; init; }

    /// <summary>Gets or sets the uniform border style around all four edges of the cell.</summary>
    public SpreadsheetBorderStyle BorderStyle { get; init; } = SpreadsheetBorderStyle.None;

    /// <summary>Gets or sets the optional border color hex (RGB or ARGB).</summary>
    public string? BorderColorHex { get; init; }

    /// <summary>Gets or sets the optional cell protection <c>locked</c> flag.</summary>
    public bool? Locked { get; init; }

    /// <summary>Gets or sets the optional cell protection <c>hidden</c> formula flag.</summary>
    public bool? HiddenFormula { get; init; }
}

/// <summary>
/// Optional per-worksheet layout, view, column width, AutoFilter, and dimension settings for
/// <see cref="StreamingWorkbookWriter.BeginSheet(string, StreamingSheetOptions, ReadOnlySpan{string})"/>.
/// </summary>
public sealed class StreamingSheetOptions
{
    /// <summary>Gets or sets explicit column widths keyed by 1-based column index.</summary>
    public IReadOnlyDictionary<int, double>? ColumnWidths { get; init; }

    /// <summary>Gets or sets positional column widths starting at column A (index 0 = column 1).</summary>
    public double[]? ColumnWidthList { get; init; }

    /// <summary>Gets or sets the number of top rows to freeze in the worksheet view.</summary>
    public int FrozenRows { get; init; }

    /// <summary>Gets or sets the number of leftmost columns to freeze in the worksheet view.</summary>
    public int FrozenColumns { get; init; }

    /// <summary>Gets or sets an explicit A1 AutoFilter range (for example, <c>"A1:E100"</c>) emitted after <c>&lt;sheetData&gt;</c>.</summary>
    public string? AutoFilterRange { get; init; }

    /// <summary>Gets or sets whether to automatically emit an <c>&lt;autoFilter&gt;</c> spanning all written rows and columns when closing the sheet.</summary>
    public bool AutoFilterAllWrittenRows { get; init; }

    /// <summary>Gets or sets an optional explicit worksheet <c>&lt;dimension ref="..."/&gt;</c> attribute (for example, <c>"A1:H10000"</c>).</summary>
    public string? DimensionRef { get; init; }

    /// <summary>Gets or sets the optional expected row count used to synthesize <c>&lt;dimension&gt;</c> when <see cref="DimensionRef"/> is not provided.</summary>
    public int? ExpectedRowCount { get; init; }

    /// <summary>Gets or sets the optional expected column count used to synthesize <c>&lt;dimension&gt;</c> when <see cref="DimensionRef"/> is not provided.</summary>
    public int? ExpectedColumnCount { get; init; }

    /// <summary>Gets or sets whether worksheet gridlines are visible (default: <see langword="true"/>).</summary>
    public bool ShowGridLines { get; init; } = true;

    /// <summary>Gets or sets whether the worksheet uses right-to-left layout.</summary>
    public bool RightToLeft { get; init; }

    /// <summary>Gets or sets the optional worksheet zoom scale percentage (10..400).</summary>
    public int? ZoomScale { get; init; }

    /// <summary>Gets or sets an optional registered style index overriding the default header row style.</summary>
    public int? HeaderStyleIndex { get; init; }
}

public sealed partial class StreamingWorkbookWriter
{
    private readonly List<string> _styleIndexStrings = new() { "0", "1", "2" };
    private List<StreamingCellStyle>? _customStyles;
    private Dictionary<StreamingCellStyle, int>? _customStyleLookup;
    private StreamingSheetOptions? _activeSheetOptions;
    private int _currentSheetMaxCol;
    private bool _hasDynamicArrayFormulas;

    /// <summary>
    /// Registers a deduplicated custom cell style in the workbook's <c>xl/styles.xml</c> table and returns its 0-based
    /// <c>s</c> index (built-in indices: <c>0</c> = Normal, <c>1</c> = Header, <c>2</c> = Date; custom styles start at <c>3</c>).
    /// </summary>
    public int RegisterStyle(StreamingCellStyle style)
    {
        ArgumentNullException.ThrowIfNull(style);
        ThrowIfUnavailable();

        _customStyles ??= new List<StreamingCellStyle>(8);
        _customStyleLookup ??= new Dictionary<StreamingCellStyle, int>(8);

        if (_customStyleLookup.TryGetValue(style, out int existingIdx))
        {
            return existingIdx;
        }

        int newIdx = 3 + _customStyles.Count;
        _customStyles.Add(style);
        _customStyleLookup[style] = newIdx;
        _styleIndexStrings.Add(newIdx.ToString(CultureInfo.InvariantCulture));
        return newIdx;
    }

    /// <summary>
    /// Starts a new worksheet configured with <paramref name="sheetOptions"/> (column widths, freeze panes,
    /// AutoFilter, <c>&lt;dimension&gt;</c>, gridlines/RTL/zoom) and optional header labels.
    /// </summary>
    public StreamingWorkbookWriter BeginSheet(
        string name,
        StreamingSheetOptions sheetOptions,
        params ReadOnlySpan<string> headers)
    {
        ArgumentNullException.ThrowIfNull(sheetOptions);
        return BeginSheetCore(name, sheetOptions, headers);
    }

    /// <summary>
    /// Streams a row of zero-boxing <see cref="StreamingCellValue"/> entries with per-cell registered style indices.
    /// Pass <c>-1</c> or omit trailing entries in <paramref name="styleIndices"/> to use default cell styling.
    /// </summary>
    public StreamingWorkbookWriter WriteStyledTypedRow(
        ReadOnlySpan<StreamingCellValue> values,
        ReadOnlySpan<int> styleIndices)
    {
        EnsureActiveSheet();
        ValidateStyleIndices(styleIndices, values.Length);
        StreamingSheetUtf8Writer w = _activeSheetWriter!;
        int rowNum = NextRowNumber();
        if (values.Length > _currentSheetMaxCol) _currentSheetMaxCol = values.Length;

        w.WriteRaw("<row r=\""u8);
        w.WriteInt32(rowNum);
        w.WriteRaw("\">"u8);

        for (int i = 0; i < values.Length; i++)
        {
            StreamingCellValue val = values[i];
            int styleIdx = i < styleIndices.Length ? styleIndices[i] : -1;
            string? styleAttr = styleIdx >= 0 ? ResolveStyleAttr(styleIdx) : null;

            if (val.Kind == StreamingCellValueKind.Empty)
            {
                if (styleAttr is not null)
                {
                    w.WriteRaw("<c r=\""u8);
                    w.WriteCellRef(rowNum, i + 1);
                    w.WriteRaw("\" s=\""u8);
                    w.WriteXmlAttrSanitized(styleAttr);
                    w.WriteRaw("\"/>"u8);
                }
                continue;
            }

            WriteTypedCell(w, rowNum, i + 1, val, styleAttr);
        }

        w.WriteRaw("</row>"u8);
        return this;
    }

    /// <summary>
    /// Streams a row of auto-typed object values with per-cell registered style indices.
    /// Pass <c>-1</c> or omit trailing entries in <paramref name="styleIndices"/> to use default cell styling.
    /// </summary>
    public StreamingWorkbookWriter WriteStyledRow(
        ReadOnlySpan<object?> values,
        ReadOnlySpan<int> styleIndices)
    {
        EnsureActiveSheet();
        ValidateStyleIndices(styleIndices, values.Length);
        StreamingSheetUtf8Writer w = _activeSheetWriter!;
        int rowNum = NextRowNumber();
        if (values.Length > _currentSheetMaxCol) _currentSheetMaxCol = values.Length;

        w.WriteRaw("<row r=\""u8);
        w.WriteInt32(rowNum);
        w.WriteRaw("\">"u8);

        for (int i = 0; i < values.Length; i++)
        {
            object? val = values[i];
            int styleIdx = i < styleIndices.Length ? styleIndices[i] : -1;
            string? styleAttr = styleIdx >= 0 ? ResolveStyleAttr(styleIdx) : null;

            if (val is null)
            {
                if (styleAttr is not null)
                {
                    w.WriteRaw("<c r=\""u8);
                    w.WriteCellRef(rowNum, i + 1);
                    w.WriteRaw("\" s=\""u8);
                    w.WriteXmlAttrSanitized(styleAttr);
                    w.WriteRaw("\"/>"u8);
                }
                continue;
            }

            WriteObjectCell(w, rowNum, i + 1, val, styleAttr);
        }

        w.WriteRaw("</row>"u8);
        return this;
    }

    private void ValidateStyleIndices(ReadOnlySpan<int> styleIndices, int cellCount)
    {
        int checkLen = Math.Min(styleIndices.Length, cellCount);
        for (int i = 0; i < checkLen; i++)
        {
            if (styleIndices[i] >= 0)
            {
                _ = ResolveStyleAttr(styleIndices[i]);
            }
        }
    }

    private string? ResolveStyleAttr(int styleIndex)
    {
        if ((uint)styleIndex >= (uint)_styleIndexStrings.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(styleIndex),
                styleIndex,
                $"Style index {styleIndex} is out of range (registered count: {_styleIndexStrings.Count}).");
        }

        return styleIndex == 0 ? null : _styleIndexStrings[styleIndex];
    }

    private static void WriteOptionalSheetDimension(StreamingSheetUtf8Writer w, StreamingSheetOptions? opts)
    {
        if (opts is null) return;

        string? dimRef = null;
        if (!string.IsNullOrWhiteSpace(opts.DimensionRef))
        {
            dimRef = opts.DimensionRef.Trim();
        }
        else if (opts.ExpectedRowCount is > 0 && opts.ExpectedColumnCount is > 0)
        {
            string endRef = A1Notation.ToCellAddress(opts.ExpectedRowCount.Value, opts.ExpectedColumnCount.Value);
            dimRef = string.Equals(endRef, "A1", StringComparison.Ordinal) ? "A1" : $"A1:{endRef}";
        }

        if (dimRef is not null)
        {
            w.WriteRaw("<dimension ref=\""u8);
            w.WriteXmlAttrSanitized(dimRef);
            w.WriteRaw("\"/>"u8);
        }
    }

    private static void WriteSheetViewsXml(StreamingSheetUtf8Writer w, int sheetIdx, StreamingSheetOptions? opts)
    {
        w.WriteRaw("<sheetViews><sheetView workbookViewId=\"0\""u8);
        if (opts is { ShowGridLines: false }) w.WriteRaw(" showGridLines=\"0\""u8);
        if (opts is { RightToLeft: true }) w.WriteRaw(" rightToLeft=\"1\""u8);
        if (opts?.ZoomScale is > 0)
        {
            w.WriteRaw(" zoomScale=\""u8);
            w.WriteInt32(Math.Clamp(opts.ZoomScale.Value, 10, 400));
            w.WriteByte((byte)'"');
        }

        if (sheetIdx == 1) w.WriteRaw(" tabSelected=\"1\""u8);

        if (opts is not null && (opts.FrozenRows > 0 || opts.FrozenColumns > 0))
        {
            int fr = Math.Max(0, opts.FrozenRows);
            int fc = Math.Max(0, opts.FrozenColumns);
            string topLeft = SpreadsheetReferenceHelper.ToCellRef(fr + 1, fc + 1);
            ReadOnlySpan<byte> activePane = (fr > 0 && fc > 0) ? "bottomRight"u8 : (fr > 0 ? "bottomLeft"u8 : "topRight"u8);

            w.WriteRaw("><pane"u8);
            if (fc > 0)
            {
                w.WriteRaw(" xSplit=\""u8);
                w.WriteInt32(fc);
                w.WriteByte((byte)'"');
            }

            if (fr > 0)
            {
                w.WriteRaw(" ySplit=\""u8);
                w.WriteInt32(fr);
                w.WriteByte((byte)'"');
            }

            w.WriteRaw(" topLeftCell=\""u8);
            w.WriteXmlAttrSanitized(topLeft);
            w.WriteRaw("\" activePane=\""u8);
            w.WriteRaw(activePane);
            w.WriteRaw("\" state=\"frozen\"/><selection pane=\""u8);
            w.WriteRaw(activePane);
            w.WriteRaw("\" activeCell=\""u8);
            w.WriteXmlAttrSanitized(topLeft);
            w.WriteRaw("\" sqref=\""u8);
            w.WriteXmlAttrSanitized(topLeft);
            w.WriteRaw("\"/></sheetView></sheetViews>"u8);
        }
        else
        {
            w.WriteRaw("/></sheetViews>"u8);
        }
    }

    private static void WriteOptionalColsXml(StreamingSheetUtf8Writer w, StreamingSheetOptions? opts)
    {
        if (opts is null || (opts.ColumnWidths is null && opts.ColumnWidthList is null))
        {
            return;
        }

        var sortedWidths = new SortedDictionary<int, double>();
        if (opts.ColumnWidthList is { Length: > 0 } arr)
        {
            for (int i = 0; i < arr.Length; i++)
            {
                if (double.IsFinite(arr[i]) && arr[i] > 0.0)
                {
                    sortedWidths[i + 1] = arr[i];
                }
            }
        }

        if (opts.ColumnWidths is not null)
        {
            foreach (KeyValuePair<int, double> kvp in opts.ColumnWidths)
            {
                if (kvp.Key >= 1 && kvp.Key <= A1CellAddress.MaxColumn && double.IsFinite(kvp.Value) && kvp.Value > 0.0)
                {
                    sortedWidths[kvp.Key] = kvp.Value;
                }
            }
        }

        if (sortedWidths.Count == 0) return;

        w.WriteRaw("<cols>"u8);
        foreach (KeyValuePair<int, double> kvp in sortedWidths)
        {
            w.WriteRaw("<col min=\""u8);
            w.WriteInt32(kvp.Key);
            w.WriteRaw("\" max=\""u8);
            w.WriteInt32(kvp.Key);
            w.WriteRaw("\" width=\""u8);
            w.WriteDouble(kvp.Value, "G6");
            w.WriteRaw("\" customWidth=\"1\"/>"u8);
        }

        w.WriteRaw("</cols>"u8);
    }

    private void WriteTrailingSheetElements(StreamingSheetUtf8Writer w)
    {
        if (_activeSheetOptions is null) return;

        string? afRef = null;
        if (!string.IsNullOrWhiteSpace(_activeSheetOptions.AutoFilterRange))
        {
            afRef = _activeSheetOptions.AutoFilterRange.Trim();
        }
        else if (_activeSheetOptions.AutoFilterAllWrittenRows && _currentRowNumber > 0 && _currentSheetMaxCol > 0)
        {
            string endCell = A1Notation.ToCellAddress(_currentRowNumber, _currentSheetMaxCol);
            afRef = $"A1:{endCell}";
        }

        if (afRef is not null)
        {
            w.WriteRaw("<autoFilter ref=\""u8);
            w.WriteXmlAttrSanitized(afRef);
            w.WriteRaw("\"/>"u8);
        }
    }

    private void WriteMetadataPart()
    {
        WriteXmlEntry(ExcelFormulaXmlCompatibility.MetadataPartPath, w =>
        {
            ExcelFormulaXmlCompatibility.BuildDynamicArrayMetadataXml().Root!.WriteTo(w);
        });
    }

    private readonly record struct StreamFontSpec(
        string Name, double SizePt, bool Bold, bool Italic, bool Strike, bool Underline, string? ColorArgb, bool UseTheme1);

    private readonly record struct StreamBorderSpec(string StyleName, string ColorArgb);

    private readonly record struct StreamXfSpec(
        int NumFmtId,
        int FontId,
        int FillId,
        int BorderId,
        TextAlignment? HAlign,
        VerticalAlignment? VAlign,
        bool WrapText,
        bool? Locked,
        bool? HiddenFormula);

    private void WriteStylesPartWithCustomStyles(
        string dateFmt, string defaultFontName, double defaultFontSizePt,
        string headerFillArgb, string headerFontArgb, string headerBorderArgb)
    {
        var customNumFmts = new List<(int Id, string Code)> { (164, dateFmt) };
        var numFmtMap = new Dictionary<string, int>(StringComparer.Ordinal) { [dateFmt] = 164 };
        int nextNumFmtId = 165;

        var fonts = new List<StreamFontSpec>
        {
            new(defaultFontName, defaultFontSizePt, false, false, false, false, null, true),
            new(defaultFontName, defaultFontSizePt, true, false, false, false, headerFontArgb, false)
        };
        var fontMap = new Dictionary<StreamFontSpec, int> { [fonts[0]] = 0, [fonts[1]] = 1 };

        // Fills: 0 = none, 1 = gray125, 2 = headerFillArgb
        var solidFills = new List<string> { headerFillArgb };
        var fillMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [headerFillArgb] = 2 };

        // Borders: 0 = empty, 1 = header bottom thin, 2+ = custom all-4-sides borders
        var customBorders = new List<StreamBorderSpec>();
        var borderMap = new Dictionary<StreamBorderSpec, int>();

        var customXfs = new List<StreamXfSpec>(_customStyles!.Count);
        for (int i = 0; i < _customStyles.Count; i++)
        {
            StreamingCellStyle s = _customStyles[i];
            int numFmtId = 0;
            if (!string.IsNullOrWhiteSpace(s.NumberFormat) && !string.Equals(s.NumberFormat, "General", StringComparison.OrdinalIgnoreCase))
            {
                numFmtId = s.NumberFormat switch
                {
                    "0" => 1,
                    "0.00" => 2,
                    "#,##0" => 3,
                    "#,##0.00" => 4,
                    "0%" => 9,
                    "0.00%" => 10,
                    _ => ResolveCustomNumFmt(s.NumberFormat, customNumFmts, numFmtMap, ref nextNumFmtId)
                };
            }

            string fName = SanitizeFast(string.IsNullOrWhiteSpace(s.FontName) ? defaultFontName : s.FontName);
            double fSize = s.FontSizePt is > 0.0 ? s.FontSizePt.Value : defaultFontSizePt;
            string? fColor = string.IsNullOrWhiteSpace(s.FontColorHex) ? null : DocumentColor.NormalizeArgbHex(s.FontColorHex);
            var fontSpec = new StreamFontSpec(fName, fSize, s.Bold, s.Italic, s.Strike, s.Underline, fColor, fColor is null);
            if (!fontMap.TryGetValue(fontSpec, out int fontId))
            {
                fontId = fonts.Count;
                fonts.Add(fontSpec);
                fontMap[fontSpec] = fontId;
            }

            int fillId = 0;
            if (!string.IsNullOrWhiteSpace(s.FillColorHex))
            {
                string fillArgb = DocumentColor.NormalizeArgbHex(s.FillColorHex);
                if (!fillMap.TryGetValue(fillArgb, out fillId))
                {
                    fillId = 2 + solidFills.Count;
                    solidFills.Add(fillArgb);
                    fillMap[fillArgb] = fillId;
                }
            }

            int borderId = 0;
            if (s.BorderStyle != SpreadsheetBorderStyle.None)
            {
                string bName = s.BorderStyle switch
                {
                    SpreadsheetBorderStyle.Medium => "medium",
                    SpreadsheetBorderStyle.Thick => "thick",
                    SpreadsheetBorderStyle.Dashed => "dashed",
                    SpreadsheetBorderStyle.Double => "double",
                    _ => "thin"
                };
                string bColor = DocumentColor.NormalizeArgbHex(
                    string.IsNullOrWhiteSpace(s.BorderColorHex) ? DocumentFluentPalette.StrokeStrong : s.BorderColorHex);
                var bSpec = new StreamBorderSpec(bName, bColor);
                if (!borderMap.TryGetValue(bSpec, out borderId))
                {
                    borderId = 2 + customBorders.Count;
                    customBorders.Add(bSpec);
                    borderMap[bSpec] = borderId;
                }
            }

            customXfs.Add(new StreamXfSpec(
                numFmtId, fontId, fillId, borderId,
                s.HorizontalAlignment, s.VerticalAlignment, s.WrapText,
                s.Locked, s.HiddenFormula));
        }

        WriteXmlEntry("xl/styles.xml", w =>
        {
            w.WriteStartElement("styleSheet", NsSpreadsheet);

            w.WriteStartElement("numFmts", NsSpreadsheet);
            w.WriteAttributeString("count", customNumFmts.Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < customNumFmts.Count; i++)
            {
                w.WriteStartElement("numFmt", NsSpreadsheet);
                w.WriteAttributeString("numFmtId", customNumFmts[i].Id.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("formatCode", customNumFmts[i].Code);
                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteStartElement("fonts", NsSpreadsheet);
            w.WriteAttributeString("count", fonts.Count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < fonts.Count; i++)
            {
                StreamFontSpec f = fonts[i];
                w.WriteStartElement("font", NsSpreadsheet);
                if (f.Bold) { w.WriteStartElement("b", NsSpreadsheet); w.WriteEndElement(); }
                if (f.Italic) { w.WriteStartElement("i", NsSpreadsheet); w.WriteEndElement(); }
                if (f.Strike) { w.WriteStartElement("strike", NsSpreadsheet); w.WriteEndElement(); }
                if (f.Underline) { w.WriteStartElement("u", NsSpreadsheet); w.WriteEndElement(); }
                w.WriteStartElement("sz", NsSpreadsheet); w.WriteAttributeString("val", f.SizePt.ToString("G", CultureInfo.InvariantCulture)); w.WriteEndElement();
                w.WriteStartElement("color", NsSpreadsheet);
                if (f.UseTheme1 || f.ColorArgb is null) w.WriteAttributeString("theme", "1");
                else w.WriteAttributeString("rgb", f.ColorArgb);
                w.WriteEndElement();
                w.WriteStartElement("name", NsSpreadsheet); w.WriteAttributeString("val", f.Name); w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteStartElement("fills", NsSpreadsheet);
            w.WriteAttributeString("count", (2 + solidFills.Count).ToString(CultureInfo.InvariantCulture));
            w.WriteStartElement("fill", NsSpreadsheet); w.WriteStartElement("patternFill", NsSpreadsheet); w.WriteAttributeString("patternType", "none"); w.WriteEndElement(); w.WriteEndElement();
            w.WriteStartElement("fill", NsSpreadsheet); w.WriteStartElement("patternFill", NsSpreadsheet); w.WriteAttributeString("patternType", "gray125"); w.WriteEndElement(); w.WriteEndElement();
            for (int i = 0; i < solidFills.Count; i++)
            {
                w.WriteStartElement("fill", NsSpreadsheet);
                w.WriteStartElement("patternFill", NsSpreadsheet);
                w.WriteAttributeString("patternType", "solid");
                w.WriteStartElement("fgColor", NsSpreadsheet); w.WriteAttributeString("rgb", solidFills[i]); w.WriteEndElement();
                w.WriteStartElement("bgColor", NsSpreadsheet); w.WriteAttributeString("indexed", "64"); w.WriteEndElement();
                w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteStartElement("borders", NsSpreadsheet);
            w.WriteAttributeString("count", (2 + customBorders.Count).ToString(CultureInfo.InvariantCulture));
            WriteEmptyBorder(w, bottomColorArgb: null);
            WriteEmptyBorder(w, bottomColorArgb: headerBorderArgb);
            for (int i = 0; i < customBorders.Count; i++)
            {
                StreamBorderSpec b = customBorders[i];
                w.WriteStartElement("border", NsSpreadsheet);
                WriteBorderSide(w, "left", b.StyleName, b.ColorArgb);
                WriteBorderSide(w, "right", b.StyleName, b.ColorArgb);
                WriteBorderSide(w, "top", b.StyleName, b.ColorArgb);
                WriteBorderSide(w, "bottom", b.StyleName, b.ColorArgb);
                w.WriteStartElement("diagonal", NsSpreadsheet); w.WriteEndElement();
                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteStartElement("cellStyleXfs", NsSpreadsheet);
            w.WriteAttributeString("count", "1");
            WriteXf(w, "0", "0", "0", "0", includeXfId: false, applyNumFmt: false, applyFont: false, applyFill: false, applyBorder: false);
            w.WriteEndElement();

            w.WriteStartElement("cellXfs", NsSpreadsheet);
            w.WriteAttributeString("count", (3 + customXfs.Count).ToString(CultureInfo.InvariantCulture));
            WriteXf(w, "0", "0", "0", "0", includeXfId: true, applyNumFmt: false, applyFont: false, applyFill: false, applyBorder: false);
            WriteXf(w, "0", "1", "2", "1", includeXfId: true, applyNumFmt: false, applyFont: true, applyFill: true, applyBorder: true);
            WriteXf(w, "164", "0", "0", "0", includeXfId: true, applyNumFmt: true, applyFont: false, applyFill: false, applyBorder: false);

            for (int i = 0; i < customXfs.Count; i++)
            {
                StreamXfSpec x = customXfs[i];
                bool hasAlign = x.HAlign.HasValue || x.VAlign.HasValue || x.WrapText;
                bool hasProt = x.Locked.HasValue || x.HiddenFormula.HasValue;

                w.WriteStartElement("xf", NsSpreadsheet);
                w.WriteAttributeString("numFmtId", x.NumFmtId.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("fontId", x.FontId.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("fillId", x.FillId.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("borderId", x.BorderId.ToString(CultureInfo.InvariantCulture));
                w.WriteAttributeString("xfId", "0");
                if (x.NumFmtId != 0) w.WriteAttributeString("applyNumberFormat", "1");
                if (x.FontId != 0) w.WriteAttributeString("applyFont", "1");
                if (x.FillId != 0) w.WriteAttributeString("applyFill", "1");
                if (x.BorderId != 0) w.WriteAttributeString("applyBorder", "1");
                if (hasAlign) w.WriteAttributeString("applyAlignment", "1");
                if (hasProt) w.WriteAttributeString("applyProtection", "1");

                if (hasAlign)
                {
                    w.WriteStartElement("alignment", NsSpreadsheet);
                    if (x.HAlign.HasValue)
                    {
                        w.WriteAttributeString("horizontal", x.HAlign.Value switch
                        {
                            TextAlignment.Center => "center",
                            TextAlignment.Right => "right",
                            TextAlignment.Justify => "justify",
                            _ => "left"
                        });
                    }
                    if (x.VAlign.HasValue)
                    {
                        w.WriteAttributeString("vertical", x.VAlign.Value switch
                        {
                            VerticalAlignment.Middle => "center",
                            VerticalAlignment.Bottom => "bottom",
                            _ => "top"
                        });
                    }
                    if (x.WrapText) w.WriteAttributeString("wrapText", "1");
                    w.WriteEndElement();
                }

                if (hasProt)
                {
                    w.WriteStartElement("protection", NsSpreadsheet);
                    if (x.Locked.HasValue) w.WriteAttributeString("locked", x.Locked.Value ? "1" : "0");
                    if (x.HiddenFormula.HasValue) w.WriteAttributeString("hidden", x.HiddenFormula.Value ? "1" : "0");
                    w.WriteEndElement();
                }

                w.WriteEndElement();
            }
            w.WriteEndElement();

            w.WriteStartElement("cellStyles", NsSpreadsheet);
            w.WriteAttributeString("count", "1");
            w.WriteStartElement("cellStyle", NsSpreadsheet);
            w.WriteAttributeString("name", "Normal");
            w.WriteAttributeString("xfId", "0");
            w.WriteAttributeString("builtinId", "0");
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("dxfs", NsSpreadsheet); w.WriteAttributeString("count", "0"); w.WriteEndElement();
            w.WriteStartElement("tableStyles", NsSpreadsheet);
            w.WriteAttributeString("count", "0");
            w.WriteAttributeString("defaultTableStyle", "TableStyleMedium2");
            w.WriteAttributeString("defaultPivotStyle", "PivotStyleLight16");
            w.WriteEndElement();

            w.WriteEndElement();
        });
    }

    private static int ResolveCustomNumFmt(
        string rawFormat,
        List<(int Id, string Code)> customNumFmts,
        Dictionary<string, int> numFmtMap,
        ref int nextNumFmtId)
    {
        string normalized = SpreadsheetStylesRegistry.NormalizeExcelFormatCode(rawFormat);
        if (numFmtMap.TryGetValue(normalized, out int id)) return id;
        id = nextNumFmtId++;
        customNumFmts.Add((id, normalized));
        numFmtMap[normalized] = id;
        return id;
    }

    private static void WriteBorderSide(XmlWriter w, string sideName, string styleName, string colorArgb)
    {
        w.WriteStartElement(sideName, NsSpreadsheet);
        w.WriteAttributeString("style", styleName);
        w.WriteStartElement("color", NsSpreadsheet);
        w.WriteAttributeString("rgb", colorArgb);
        w.WriteEndElement();
        w.WriteEndElement();
    }
}
