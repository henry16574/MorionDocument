using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;

namespace Morion.Document.Spreadsheet;

internal static partial class SpreadsheetXmlWriter
{
    private readonly struct SortableCellEntry
    {
        public readonly long PackedCoord;
        public readonly SpreadsheetCellBuilder? Cell;

        public SortableCellEntry(long packedCoord, SpreadsheetCellBuilder? cell)
        {
            PackedCoord = packedCoord;
            Cell = cell;
        }
    }

    private sealed class SortableCellEntryComparer : IComparer<SortableCellEntry>
    {
        public static readonly SortableCellEntryComparer Instance = new();
        public int Compare(SortableCellEntry x, SortableCellEntry y) => x.PackedCoord.CompareTo(y.PackedCoord);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long PackRowCol(int row, int col) => ((long)row << 20) | (uint)col;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int UnpackRow(long packed) => (int)(packed >> 20);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int UnpackCol(long packed) => (int)(packed & 0xFFFFFL);

    private static int ResolveSharedStringIndex(
        string? rawText,
        List<string> sharedStrings,
        Dictionary<string, int> sharedStringIndex)
    {
        string raw = rawText ?? string.Empty;
        if (sharedStringIndex.TryGetValue(raw, out int existingIdx))
        {
            return existingIdx;
        }

        string clean = SanitizeXmlFast(raw);
        if (!ReferenceEquals(clean, raw) && sharedStringIndex.TryGetValue(clean, out existingIdx))
        {
            return existingIdx;
        }

        int newIdx = sharedStrings.Count;
        sharedStrings.Add(clean);
        sharedStringIndex[clean] = newIdx;
        return newIdx;
    }

    private static bool HasMultiCellSpill(
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? spillOrigins)
    {
        if (spillOrigins is null || spillOrigins.Count == 0)
        {
            return false;
        }

        foreach (FormulaArea area in spillOrigins.Values)
        {
            if (area.RowCount > 1 || area.ColCount > 1)
            {
                return true;
            }
        }

        return false;
    }

    private static byte[] BuildDirectFastPackage(WorkbookBuilder workbook, string mainContentType)
    {
        int[]? namedRangeLocalIds = null;
        if (workbook.NamedRanges.Count > 0)
        {
            namedRangeLocalIds = new int[workbook.NamedRanges.Count];
            for (int i = 0; i < workbook.NamedRanges.Count; i++)
            {
                NamedRangeModel nr = workbook.NamedRanges[i];
                namedRangeLocalIds[i] = string.IsNullOrEmpty(nr.LocalSheetName)
                    ? -1
                    : ResolveNamedRangeLocalSheetIndex(workbook, nr);
            }
        }

        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas =
            EvaluateBuilderFormulas(workbook, out IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? spillOrigins);

        if (HasMultiCellSpill(spillOrigins))
        {
            return BuildRichOpcPackage(workbook, mainContentType, evaluatedFormulas, spillOrigins);
        }

        int totalCells = 0;
        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            WorksheetBuilder ws = workbook.Sheets[i];
            totalCells += ws.CanUseCompactCells ? ws.CompactCellCount : ws.Cells.Count;
        }

        DateTime utc = workbook.Metadata.ModifiedUtcValue;
        if (utc.Year < 1980)
        {
            utc = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        }
        var entryTimestamp = new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

        int estimatedZipBytes = Math.Clamp(3072 + (totalCells * 8), 4096, 1024 * 1024);
        using var zipOut = new MemoryStream(estimatedZipBytes);

        var styles = new SpreadsheetStylesRegistry(workbook.DefaultFontName, workbook.DefaultFontSizePt);
        var sharedStrings = new List<string>(32);
        var sharedStringIndex = new Dictionary<string, int>(32, StringComparer.Ordinal);
        int sheetCount = workbook.Sheets.Count;
        bool hasTheme = workbook.Theme is not null;

        using (var archive = new ZipArchive(zipOut, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteContentTypesEntry(archive, entryTimestamp, sheetCount, hasTheme, mainContentType);
            WriteRootRelsEntry(archive, entryTimestamp);
            WriteWorkbookRelsEntry(archive, entryTimestamp, sheetCount, hasTheme);
            WriteCorePropsEntry(archive, entryTimestamp, workbook.Metadata);
            WriteAppPropsEntry(archive, entryTimestamp);
            WriteWorkbookXmlEntry(archive, entryTimestamp, workbook, namedRangeLocalIds);

            for (int i = 0; i < sheetCount; i++)
            {
                string partName = i switch
                {
                    0 => "xl/worksheets/sheet1.xml",
                    1 => "xl/worksheets/sheet2.xml",
                    2 => "xl/worksheets/sheet3.xml",
                    _ => string.Create(CultureInfo.InvariantCulture, $"xl/worksheets/sheet{i + 1}.xml")
                };

                ZipArchiveEntry entry = archive.CreateEntry(partName, CompressionLevel.Fastest);
                entry.LastWriteTime = entryTimestamp;
                using Stream entryStream = entry.Open();
                var w = new SpreadsheetUtf8BufferWriter(entryStream, 32768);
                try
                {
                    WriteWorksheetXmlUtf8(
                        ref w,
                        workbook.Sheets[i],
                        isFirstSheet: i == 0,
                        styles,
                        sharedStrings,
                        sharedStringIndex,
                        evaluatedFormulas,
                        spillOrigins);
                }
                finally
                {
                    w.FlushAndReturn();
                }
            }

            string tableStyle = "TableStyleMedium2";
            string pivotStyle = "PivotStyleLight16";
            if (workbook.Theme is { } theme)
            {
                tableStyle = theme.Styles.ExcelTableStyle;
                pivotStyle = theme.Styles.ExcelPivotStyle;
                byte[] themeBytes = GetOrBuildThemeXmlBytes(theme);
                ZipArchiveEntry themeEntry = archive.CreateEntry("xl/theme/theme1.xml", CompressionLevel.Fastest);
                themeEntry.LastWriteTime = entryTimestamp;
                using Stream ts = themeEntry.Open();
                ts.Write(themeBytes, 0, themeBytes.Length);
            }

            {
                ZipArchiveEntry stylesEntry = archive.CreateEntry("xl/styles.xml", CompressionLevel.Fastest);
                stylesEntry.LastWriteTime = entryTimestamp;
                using Stream ss = stylesEntry.Open();
                var w = new SpreadsheetUtf8BufferWriter(ss, 4096);
                try
                {
                    styles.WriteStylesXmlUtf8(ref w, tableStyle, pivotStyle);
                }
                finally
                {
                    w.FlushAndReturn();
                }
            }

            {
                ZipArchiveEntry sstEntry = archive.CreateEntry("xl/sharedStrings.xml", CompressionLevel.Fastest);
                sstEntry.LastWriteTime = entryTimestamp;
                using Stream ssts = sstEntry.Open();
                var w = new SpreadsheetUtf8BufferWriter(ssts, 8192);
                try
                {
                    WriteSharedStringsXmlUtf8(ref w, sharedStrings);
                }
                finally
                {
                    w.FlushAndReturn();
                }
            }
        }

        return zipOut.ToArray();
    }

    private static void WriteWorksheetXmlUtf8(
        ref SpreadsheetUtf8BufferWriter w,
        WorksheetBuilder ws,
        bool isFirstSheet,
        SpreadsheetStylesRegistry styles,
        List<string> sharedStrings,
        Dictionary<string, int> sharedStringIndex,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? spillOrigins)
    {
        w.WriteRaw("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"u8);

        bool hasTabColor = !string.IsNullOrEmpty(ws.TabColorHex);
        bool hasFitToPage = ws.PageSetupConfig.FitToWidthPages.HasValue;
        if (hasTabColor || hasFitToPage)
        {
            w.WriteRaw("<sheetPr>"u8);
            if (hasTabColor)
            {
                w.WriteRaw("<tabColor rgb=\""u8);
                w.WriteXmlEscapedAttr(ws.TabColorHex.AsSpan());
                w.WriteRaw("\"/>"u8);
            }
            if (hasFitToPage)
            {
                w.WriteRaw("<pageSetUpPr fitToPage=\"1\"/>"u8);
            }
            w.WriteRaw("</sheetPr>"u8);
        }

        w.WriteRaw("<dimension ref=\""u8);
        if (TryComputeDimensionCoords(ws, evaluatedFormulas, out int minR, out int minC, out int maxR, out int maxC))
        {
            w.WriteRangeRef(minR, minC, maxR, maxC);
        }
        else
        {
            w.WriteRaw("A1"u8);
        }
        w.WriteRaw("\"/>"u8);

        w.WriteRaw(isFirstSheet
            ? "<sheetViews><sheetView workbookViewId=\"0\" tabSelected=\"1\""u8
            : "<sheetViews><sheetView workbookViewId=\"0\""u8);

        if (ws.FrozenRows > 0 || ws.FrozenCols > 0)
        {
            w.WriteRaw("><pane"u8);
            if (ws.FrozenCols > 0)
            {
                w.WriteRaw(" xSplit=\""u8);
                w.WriteInt32(ws.FrozenCols);
                w.WriteByte((byte)'"');
            }
            if (ws.FrozenRows > 0)
            {
                w.WriteRaw(" ySplit=\""u8);
                w.WriteInt32(ws.FrozenRows);
                w.WriteByte((byte)'"');
            }

            ReadOnlySpan<byte> activePane = (ws.FrozenRows > 0 && ws.FrozenCols > 0)
                ? "bottomRight"u8
                : (ws.FrozenRows > 0 ? "bottomLeft"u8 : "topRight"u8);

            w.WriteRaw(" topLeftCell=\""u8);
            w.WriteCellRef(ws.FrozenRows + 1, ws.FrozenCols + 1);
            w.WriteRaw("\" activePane=\""u8);
            w.WriteRaw(activePane);
            w.WriteRaw("\" state=\"frozen\"/><selection pane=\""u8);
            w.WriteRaw(activePane);
            w.WriteRaw("\" activeCell=\""u8);
            w.WriteCellRef(ws.FrozenRows + 1, ws.FrozenCols + 1);
            w.WriteRaw("\" sqref=\""u8);
            w.WriteCellRef(ws.FrozenRows + 1, ws.FrozenCols + 1);
            w.WriteRaw("\"/></sheetView></sheetViews>"u8);
        }
        else
        {
            w.WriteRaw("/></sheetViews>"u8);
        }

        w.WriteRaw("<sheetFormatPr defaultRowHeight=\"18\"/>"u8);

        List<(int Col, double Width)>? widths = ComputeResolvedColumnWidths(ws);
        if (widths is not null && widths.Count > 0)
        {
            w.WriteRaw("<cols>"u8);
            for (int i = 0; i < widths.Count; i++)
            {
                (int colIdx, double width) = widths[i];
                w.WriteRaw("<col min=\""u8);
                w.WriteInt32(colIdx);
                w.WriteRaw("\" max=\""u8);
                w.WriteInt32(colIdx);
                w.WriteRaw("\" width=\""u8);
                w.WriteDoubleGeneral(width);
                w.WriteRaw("\" customWidth=\"1\"/>"u8);
            }
            w.WriteRaw("</cols>"u8);
        }

        if (ws.CanUseCompactCells && evaluatedFormulas is null && AreAllRowHeightsCoveredByCompactCells(ws))
        {
            WriteCompactSheetDataUtf8(ref w, ws, styles, sharedStrings, sharedStringIndex);
        }
        else
        {
            WriteRichSheetDataUtf8(ref w, ws, styles, sharedStrings, sharedStringIndex, evaluatedFormulas, spillOrigins);
        }

        if (!string.IsNullOrWhiteSpace(ws.AutoFilterRange))
        {
            w.WriteRaw("<autoFilter ref=\""u8);
            w.WriteXmlEscapedAttr(ws.AutoFilterRange.AsSpan());
            w.WriteRaw("\"/>"u8);
        }

        if (ws.MergedRanges.Count > 0)
        {
            w.WriteRaw("<mergeCells count=\""u8);
            w.WriteInt32(ws.MergedRanges.Count);
            w.WriteRaw("\">"u8);
            for (int i = 0; i < ws.MergedRanges.Count; i++)
            {
                w.WriteRaw("<mergeCell ref=\""u8);
                w.WriteXmlEscapedAttr(ws.MergedRanges[i].AsSpan());
                w.WriteRaw("\"/>"u8);
            }
            w.WriteRaw("</mergeCells>"u8);
        }

        SpreadsheetPageSetup ps = ws.PageSetupConfig;
        w.WriteRaw("<pageMargins left=\""u8);
        w.WriteDoubleGeneral(ps.MarginLeftInches);
        w.WriteRaw("\" right=\""u8);
        w.WriteDoubleGeneral(ps.MarginRightInches);
        w.WriteRaw("\" top=\""u8);
        w.WriteDoubleGeneral(ps.MarginTopInches);
        w.WriteRaw("\" bottom=\""u8);
        w.WriteDoubleGeneral(ps.MarginBottomInches);
        w.WriteRaw("\" header=\"0.3\" footer=\"0.3\"/><pageSetup paperSize=\""u8);
        w.WriteInt32(ps.PaperSizeCode);
        w.WriteRaw(ps.Orientation == PageOrientation.Landscape
            ? "\" orientation=\"landscape\""u8
            : "\" orientation=\"portrait\""u8);
        if (ps.FitToWidthPages.HasValue)
        {
            w.WriteRaw(" fitToWidth=\""u8);
            w.WriteInt32(ps.FitToWidthPages.Value);
            w.WriteRaw("\" fitToHeight=\""u8);
            w.WriteInt32(ps.FitToHeightPages ?? 0);
            w.WriteByte((byte)'"');
        }
        w.WriteRaw("/></worksheet>"u8);
    }

    private static List<(int Col, double Width)>? ComputeResolvedColumnWidths(WorksheetBuilder ws)
    {
        if (!ws.AutoFitRequested && ws.ColumnWidthsMap.Count == 0)
        {
            return null;
        }

        var map = new Dictionary<int, double>(ws.ColumnWidthsMap);
        if (ws.AutoFitRequested)
        {
            var maxLens = new Dictionary<int, int>();
            if (ws.CanUseCompactCells)
            {
                List<CompactWorksheetCell[]>? chunks = ws.CompactChunks;
                int count = ws.CompactCellCount;
                if (chunks is not null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        ref readonly CompactWorksheetCell c = ref chunks[i >> 10][i & (WorksheetBuilder.CompactChunkCapacity - 1)];
                        int len = c.EstimateDisplayLength();
                        if (!maxLens.TryGetValue(c.Col, out int cur) || len > cur)
                        {
                            maxLens[c.Col] = len;
                        }
                    }
                }
            }
            else
            {
                foreach (KeyValuePair<(int Row, int Col), SpreadsheetCellBuilder> kvp in ws.Cells)
                {
                    int len = kvp.Value.EstimateDisplayLength();
                    if (!maxLens.TryGetValue(kvp.Key.Col, out int cur) || len > cur)
                    {
                        maxLens[kvp.Key.Col] = len;
                    }
                }
            }

            foreach (KeyValuePair<int, int> kvp in maxLens)
            {
                if (!map.ContainsKey(kvp.Key))
                {
                    double clamped = Math.Clamp(kvp.Value + ws.AutoFitPadding, ws.AutoFitMinWidth, ws.AutoFitMaxWidth);
                    map[kvp.Key] = Math.Round(clamped, 2);
                }
            }
        }

        if (map.Count == 0)
        {
            return null;
        }

        var sorted = new List<(int Col, double Width)>(map.Count);
        foreach (KeyValuePair<int, double> kvp in map)
        {
            sorted.Add((kvp.Key, kvp.Value));
        }
        sorted.Sort(static (a, b) => a.Col.CompareTo(b.Col));
        return sorted;
    }

    private static bool AreAllRowHeightsCoveredByCompactCells(WorksheetBuilder ws)
    {
        if (ws.RowHeightsMap.Count == 0)
        {
            return true;
        }

        int count = ws.CompactCellCount;
        List<CompactWorksheetCell[]>? chunks = ws.CompactChunks;
        if (count == 0 || chunks is null)
        {
            return false;
        }

        if (ws.RowHeightsMap.Count == 1 && ws.RowHeightsMap.ContainsKey(chunks[0][0].Row))
        {
            return true;
        }

        var presentRows = new HashSet<int>();
        int prevRow = -1;
        for (int i = 0; i < count; i++)
        {
            int r = chunks[i >> 10][i & (WorksheetBuilder.CompactChunkCapacity - 1)].Row;
            if (r != prevRow)
            {
                presentRows.Add(r);
                prevRow = r;
            }
        }

        foreach (int r in ws.RowHeightsMap.Keys)
        {
            if (!presentRows.Contains(r))
            {
                return false;
            }
        }

        return true;
    }

    private static void WriteCompactSheetDataUtf8(
        ref SpreadsheetUtf8BufferWriter w,
        WorksheetBuilder ws,
        SpreadsheetStylesRegistry styles,
        List<string> sharedStrings,
        Dictionary<string, int> sharedStringIndex)
    {
        int count = ws.CompactCellCount;
        List<CompactWorksheetCell[]>? chunks = ws.CompactChunks;
        if (count == 0 || chunks is null)
        {
            w.WriteRaw("<sheetData/>"u8);
            return;
        }

        w.WriteRaw("<sheetData>"u8);

        bool hasColumnFormats = ws.ColumnFormatsMap.Count > 0;
        bool hasRowHeights = ws.RowHeightsMap.Count > 0;
        string hdrFill = ws.CompactHeaderFillHex;
        string hdrFont = ws.CompactHeaderFontHex;
        string hdrBorder = ws.CompactHeaderBorderHex;
        string dataBorder = ws.CompactDataBorderHex;

        int cachedHeaderXf = -1;
        int cachedDataXf = -1;
        int cachedDateXf = -1;

        int currentRow = -1;
        for (int i = 0; i < count; i++)
        {
            ref readonly CompactWorksheetCell cell = ref chunks[i >> 10][i & (WorksheetBuilder.CompactChunkCapacity - 1)];
            if (cell.Row != currentRow)
            {
                if (currentRow >= 0)
                {
                    w.WriteRaw("</row>"u8);
                }

                currentRow = cell.Row;
                w.WriteRaw("<row r=\""u8);
                w.WriteInt32(currentRow);
                if (hasRowHeights && ws.RowHeightsMap.TryGetValue(currentRow, out double ht))
                {
                    w.WriteRaw("\" ht=\""u8);
                    w.WriteDoubleGeneral(ht);
                    w.WriteRaw("\" customHeight=\"1\">"u8);
                }
                else
                {
                    w.WriteRaw("\">"u8);
                }
            }

            int col = cell.Col;
            int styleIdx;
            if (!hasColumnFormats)
            {
                if (cell.StyleKind == CompactCellStyleKind.Header)
                {
                    styleIdx = cachedHeaderXf >= 0
                        ? cachedHeaderXf
                        : (cachedHeaderXf = styles.ResolveHeaderPresetStyleIndex(hdrFill, hdrFont, hdrBorder, null));
                }
                else if (cell.ValueKind == CompactCellValueKind.Date)
                {
                    styleIdx = cachedDateXf >= 0
                        ? cachedDateXf
                        : (cachedDateXf = styles.ResolveDataRowPresetStyleIndex(dataBorder, "yyyy-mm-dd"));
                }
                else
                {
                    styleIdx = cachedDataXf >= 0
                        ? cachedDataXf
                        : (cachedDataXf = styles.ResolveDataRowPresetStyleIndex(dataBorder, null));
                }
            }
            else
            {
                ws.ColumnFormatsMap.TryGetValue(col, out string? colFmt);
                styleIdx = cell.StyleKind == CompactCellStyleKind.Header
                    ? styles.ResolveHeaderPresetStyleIndex(hdrFill, hdrFont, hdrBorder, colFmt)
                    : styles.ResolveDataRowPresetStyleIndex(dataBorder, cell.ValueKind == CompactCellValueKind.Date ? "yyyy-mm-dd" : colFmt);
            }

            w.WriteRaw("<c r=\""u8);
            w.WriteCellRef(currentRow, col);
            if (styleIdx > 0)
            {
                w.WriteRaw("\" s=\""u8);
                w.WriteInt32(styleIdx);
            }

            switch (cell.ValueKind)
            {
                case CompactCellValueKind.Text:
                    int sstIdx = ResolveSharedStringIndex(cell.Text, sharedStrings, sharedStringIndex);
                    w.WriteRaw("\" t=\"s\"><v>"u8);
                    w.WriteInt32(sstIdx);
                    w.WriteRaw("</v></c>"u8);
                    break;

                case CompactCellValueKind.Int64:
                    w.WriteRaw("\"><v>"u8);
                    w.WriteInt64(cell.NumericBits);
                    w.WriteRaw("</v></c>"u8);
                    break;

                case CompactCellValueKind.Double:
                case CompactCellValueKind.Date:
                    double num = BitConverter.Int64BitsToDouble(cell.NumericBits);
                    if (!double.IsFinite(num))
                    {
                        w.WriteRaw("\" t=\"e\"><v>#NUM!</v></c>"u8);
                    }
                    else
                    {
                        w.WriteRaw("\"><v>"u8);
                        w.WriteDoubleG17(num);
                        w.WriteRaw("</v></c>"u8);
                    }
                    break;

                case CompactCellValueKind.ExactNumericText:
                    w.WriteRaw("\"><v>"u8);
                    w.WriteXmlEscapedText(cell.Text.AsSpan());
                    w.WriteRaw("</v></c>"u8);
                    break;

                case CompactCellValueKind.Boolean:
                    w.WriteRaw(cell.NumericBits != 0
                        ? "\" t=\"b\"><v>1</v></c>"u8
                        : "\" t=\"b\"><v>0</v></c>"u8);
                    break;

                default:
                    w.WriteRaw("\"/>"u8);
                    break;
            }
        }

        if (currentRow >= 0)
        {
            w.WriteRaw("</row>"u8);
        }

        w.WriteRaw("</sheetData>"u8);
    }

    private static void WriteRichSheetDataUtf8(
        ref SpreadsheetUtf8BufferWriter w,
        WorksheetBuilder ws,
        SpreadsheetStylesRegistry styles,
        List<string> sharedStrings,
        Dictionary<string, int> sharedStringIndex,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaArea>? spillOrigins)
    {
        Dictionary<(int Row, int Col), SpreadsheetCellBuilder> cellsMap = ws.Cells;
        Dictionary<(int Row, int Col), FormulaValue>? spilledMap = null;
        int maxEntries = cellsMap.Count + ws.RowHeightsMap.Count + (evaluatedFormulas?.Count ?? 0);
        if (maxEntries == 0)
        {
            w.WriteRaw("<sheetData/>"u8);
            return;
        }

        SortableCellEntry[] rented = ArrayPool<SortableCellEntry>.Shared.Rent(maxEntries);
        int count = 0;
        try
        {
            foreach (KeyValuePair<(int Row, int Col), SpreadsheetCellBuilder> kvp in cellsMap)
            {
                rented[count++] = new SortableCellEntry(PackRowCol(kvp.Key.Row, kvp.Key.Col), kvp.Value);
            }

            if (evaluatedFormulas is not null)
            {
                foreach (KeyValuePair<(string SheetName, int Row1Based, int Column1Based), FormulaValue> kvp in evaluatedFormulas)
                {
                    if (!StringComparer.OrdinalIgnoreCase.Equals(kvp.Key.SheetName, ws.Name)) continue;
                    var coord = (kvp.Key.Row1Based, kvp.Key.Column1Based);
                    if (cellsMap.TryGetValue(coord, out SpreadsheetCellBuilder? existingCell) &&
                        existingCell.ValueKind != SpreadsheetCellValueKind.Empty)
                    {
                        continue;
                    }

                    spilledMap ??= new Dictionary<(int Row, int Col), FormulaValue>();
                    spilledMap[coord] = kvp.Value;
                    if (existingCell is null)
                    {
                        rented[count++] = new SortableCellEntry(PackRowCol(coord.Row1Based, coord.Column1Based), null);
                    }
                }
            }

            foreach (int r in ws.RowHeightsMap.Keys)
            {
                rented[count++] = new SortableCellEntry(PackRowCol(r, 0), null);
            }

            if (count == 0)
            {
                w.WriteRaw("<sheetData/>"u8);
                return;
            }

            rented.AsSpan(0, count).Sort(SortableCellEntryComparer.Instance);
            w.WriteRaw("<sheetData>"u8);

            int idx = 0;
            while (idx < count)
            {
                int rowNum = UnpackRow(rented[idx].PackedCoord);
                w.WriteRaw("<row r=\""u8);
                w.WriteInt32(rowNum);
                if (ws.RowHeightsMap.TryGetValue(rowNum, out double ht))
                {
                    w.WriteRaw("\" ht=\""u8);
                    w.WriteDoubleGeneral(ht);
                    w.WriteRaw("\" customHeight=\"1\">"u8);
                }
                else
                {
                    w.WriteRaw("\">"u8);
                }

                while (idx < count && UnpackRow(rented[idx].PackedCoord) == rowNum)
                {
                    int colNum = UnpackCol(rented[idx].PackedCoord);
                    SpreadsheetCellBuilder? cell = rented[idx].Cell;
                    idx++;
                    if (colNum == 0)
                    {
                        continue;
                    }

                    w.WriteRaw("<c r=\""u8);
                    w.WriteCellRef(rowNum, colNum);

                    if (cell is null)
                    {
                        if (spilledMap is not null && spilledMap.TryGetValue((rowNum, colNum), out FormulaValue spilledVal))
                        {
                            WriteFormulaResultAttributesAndValueUtf8(ref w, spilledVal, formulaText: null, spillArea: default, hasSpillArea: false);
                        }
                        else
                        {
                            w.WriteRaw("\"/>"u8);
                        }
                        continue;
                    }

                    ws.ColumnFormatsMap.TryGetValue(colNum, out string? colFmt);
                    bool isUnderline = ws.AutoHyperlinkStyledCells.Count > 0 && ws.AutoHyperlinkStyledCells.Contains((rowNum, colNum));
                    int styleIdx = styles.ResolveStyleIndex(cell, colFmt, isUnderline);
                    if (styleIdx > 0)
                    {
                        w.WriteRaw("\" s=\""u8);
                        w.WriteInt32(styleIdx);
                    }

                    switch (cell.ValueKind)
                    {
                        case SpreadsheetCellValueKind.Empty:
                            if (spilledMap is not null && spilledMap.TryGetValue((rowNum, colNum), out FormulaValue emptySpilledVal))
                            {
                                WriteFormulaResultAttributesAndValueUtf8(ref w, emptySpilledVal, formulaText: null, spillArea: default, hasSpillArea: false);
                            }
                            else
                            {
                                w.WriteRaw("\"/>"u8);
                            }
                            break;

                        case SpreadsheetCellValueKind.Text:
                            int sstIdx = ResolveSharedStringIndex(cell.StringValue, sharedStrings, sharedStringIndex);
                            w.WriteRaw("\" t=\"s\"><v>"u8);
                            w.WriteInt32(sstIdx);
                            w.WriteRaw("</v></c>"u8);
                            break;

                        case SpreadsheetCellValueKind.Number:
                            if (cell.HasExactInt64)
                            {
                                w.WriteRaw("\"><v>"u8);
                                w.WriteInt64(cell.ExactInt64Value);
                                w.WriteRaw("</v></c>"u8);
                            }
                            else if (!double.IsFinite(cell.NumericValue))
                            {
                                w.WriteRaw("\" t=\"e\"><v>#NUM!</v></c>"u8);
                            }
                            else if (cell.ExactNumericText is not null)
                            {
                                w.WriteRaw("\"><v>"u8);
                                w.WriteXmlEscapedText(cell.ExactNumericText.AsSpan());
                                w.WriteRaw("</v></c>"u8);
                            }
                            else
                            {
                                w.WriteRaw("\"><v>"u8);
                                w.WriteDoubleG17(cell.NumericValue);
                                w.WriteRaw("</v></c>"u8);
                            }
                            break;

                        case SpreadsheetCellValueKind.Boolean:
                            w.WriteRaw(cell.BoolValue
                                ? "\" t=\"b\"><v>1</v></c>"u8
                                : "\" t=\"b\"><v>0</v></c>"u8);
                            break;

                        case SpreadsheetCellValueKind.Formula:
                            string fText = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(
                                SanitizeXmlFast(cell.FormulaText ?? "0"));
                            FormulaArea spillArea = default;
                            bool hasSpill = spillOrigins is not null &&
                                            spillOrigins.TryGetValue((ws.Name, rowNum, colNum), out spillArea) &&
                                            (spillArea.RowCount > 1 || spillArea.ColCount > 1);
                            if (evaluatedFormulas is not null &&
                                evaluatedFormulas.TryGetValue((ws.Name, rowNum, colNum), out FormulaValue evaluated))
                            {
                                WriteFormulaResultAttributesAndValueUtf8(ref w, evaluated, fText, spillArea, hasSpill);
                            }
                            else
                            {
                                w.WriteRaw("\">"u8);
                                WriteFormulaElementUtf8(ref w, fText, spillArea, hasSpill);
                                w.WriteRaw("</c>"u8);
                            }
                            break;
                    }
                }

                w.WriteRaw("</row>"u8);
            }

            w.WriteRaw("</sheetData>"u8);
        }
        finally
        {
            ArrayPool<SortableCellEntry>.Shared.Return(rented, clearArray: true);
        }
    }

    private static void WriteFormulaElementUtf8(
        ref SpreadsheetUtf8BufferWriter w,
        string cleanFormula,
        FormulaArea spillArea,
        bool hasSpillArea)
    {
        if (hasSpillArea)
        {
            w.WriteRaw("<f t=\"array\" ref=\""u8);
            w.WriteRangeRef(spillArea.StartRow, spillArea.StartCol, spillArea.EndRow, spillArea.EndCol);
            w.WriteRaw("\">"u8);
        }
        else
        {
            w.WriteRaw("<f>"u8);
        }
        w.WriteXmlEscapedText(cleanFormula.AsSpan());
        w.WriteRaw("</f>"u8);
    }

    private static void WriteFormulaResultAttributesAndValueUtf8(
        ref SpreadsheetUtf8BufferWriter w,
        FormulaValue result,
        string? formulaText,
        FormulaArea spillArea,
        bool hasSpillArea)
    {
        if (result.Kind == FormulaValueKind.Array)
        {
            result = result.AsScalar();
        }
        else if (result.Kind == FormulaValueKind.Lambda)
        {
            result = FormulaValue.FromError(FormulaValue.CalcError);
        }

        switch (result.Kind)
        {
            case FormulaValueKind.Number:
                if (!double.IsFinite(result.NumberValue))
                {
                    w.WriteRaw("\" t=\"e\">"u8);
                    if (formulaText is not null) WriteFormulaElementUtf8(ref w, formulaText, spillArea, hasSpillArea);
                    w.WriteRaw("<v>#NUM!</v></c>"u8);
                }
                else
                {
                    w.WriteRaw("\">"u8);
                    if (formulaText is not null) WriteFormulaElementUtf8(ref w, formulaText, spillArea, hasSpillArea);
                    w.WriteRaw("<v>"u8);
                    w.WriteDoubleG17(result.NumberValue);
                    w.WriteRaw("</v></c>"u8);
                }
                break;

            case FormulaValueKind.Text:
                w.WriteRaw("\" t=\"str\">"u8);
                if (formulaText is not null) WriteFormulaElementUtf8(ref w, formulaText, spillArea, hasSpillArea);
                w.WriteRaw("<v>"u8);
                w.WriteXmlEscapedText(SanitizeXmlFast(result.TextValue).AsSpan());
                w.WriteRaw("</v></c>"u8);
                break;

            case FormulaValueKind.Boolean:
                w.WriteRaw("\" t=\"b\">"u8);
                if (formulaText is not null) WriteFormulaElementUtf8(ref w, formulaText, spillArea, hasSpillArea);
                w.WriteRaw(result.BooleanValue ? "<v>1</v></c>"u8 : "<v>0</v></c>"u8);
                break;

            case FormulaValueKind.Error:
                w.WriteRaw("\" t=\"e\">"u8);
                if (formulaText is not null) WriteFormulaElementUtf8(ref w, formulaText, spillArea, hasSpillArea);
                w.WriteRaw("<v>"u8);
                w.WriteXmlEscapedText(result.ErrorCode.AsSpan());
                w.WriteRaw("</v></c>"u8);
                break;

            default:
                w.WriteRaw("\">"u8);
                if (formulaText is not null) WriteFormulaElementUtf8(ref w, formulaText, spillArea, hasSpillArea);
                w.WriteRaw("<v>0</v></c>"u8);
                break;
        }
    }
}
