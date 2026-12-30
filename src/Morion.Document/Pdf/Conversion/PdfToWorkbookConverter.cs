using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed, zero-dependency, NativeAOT-compatible PDF to editable Excel (<c>.xlsx</c>) converter.
/// Clusters PDF text fragments into structured rows and columns (honoring bordered table grids and
/// borderless X-interval column projections), auto-types numbers, percentages, booleans, and dates,
/// applies subtle header styling, and computes CJK-aware column widths so cells are not truncated.
/// </summary>
public static partial class PdfToWorkbookConverter
{
    private static readonly SearchValues<char> CurrencyPrefixChars = SearchValues.Create("$€£¥");
    private static readonly SearchValues<char> AllowedNumberChars = SearchValues.Create("0123456789.,+-");

    private static readonly string[] SupportedDateFormats =
    [
        "yyyy-MM-dd",
        "yyyy/MM/dd",
        "yyyy-M-d",
        "yyyy/M/d",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-ddTHH:mm:ss",
        "MM/dd/yyyy",
        "M/d/yyyy",
        "dd-MMM-yyyy",
        "MMM dd, yyyy"
    ];

    private sealed record ExtractedSheetCell(
        string Text,
        bool IsBold,
        TextAlignment Alignment,
        int ColSpan = 1,
        int RowSpan = 1,
        bool IsMergedContinuation = false,
        string? FillColorHex = null,
        string? TextColorHex = null);

    private sealed record ExtractedSheetRow(
        double TopPt,
        List<ExtractedSheetCell> Cells,
        bool IsHeaderCandidate,
        bool IsFullWidthBanner = false);

    private readonly record struct ColumnBand(double MinLeftPt, double MaxRightPt)
    {
        public double CenterPt => (MinLeftPt + MaxRightPt) * 0.5;
    }

    private sealed record TextLineRow(double TopPt, double BaselinePt, double AvgFontPt, List<PdfLayoutLine> Segments);

    /// <summary>
    /// Converts a PDF file on disk into an editable Excel (<c>.xlsx</c>) workbook in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.xlsx</c> package bytes.</returns>
    public static byte[] Convert(string pdfPath, PdfToWorkbookOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        options ??= new PdfToWorkbookOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfPath, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts an in-memory PDF byte array into an editable Excel (<c>.xlsx</c>) workbook.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.xlsx</c> package bytes.</returns>
    public static byte[] Convert(byte[] pdfBytes, PdfToWorkbookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        options ??= new PdfToWorkbookOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts a readable PDF stream into an editable Excel (<c>.xlsx</c>) workbook.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.xlsx</c> package bytes.</returns>
    public static byte[] Convert(Stream pdfStream, PdfToWorkbookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfStream);
        options ??= new PdfToWorkbookOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfStream, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts an already opened <see cref="PdfReaderDocument"/> into an editable Excel (<c>.xlsx</c>) workbook.
    /// </summary>
    /// <param name="document">Opened PDF document reader instance.</param>
    /// <param name="options">Optional conversion settings.</param>
    /// <returns>The generated <c>.xlsx</c> package bytes.</returns>
    public static byte[] Convert(PdfReaderDocument document, PdfToWorkbookOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return BuildWorkbook(document, options ?? new PdfToWorkbookOptions()).ToBytes();
    }

    /// <summary>
    /// Converts a PDF file on disk and saves the resulting editable Excel workbook (<c>.xlsx</c> or <c>.xltx</c>)
    /// to <paramref name="outputXlsxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputXlsxPath">Destination workbook file path.</param>
    /// <param name="options">Optional conversion settings.</param>
    public static void SaveAsWorkbook(string inputPdfPath, string outputXlsxPath, PdfToWorkbookOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputXlsxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputXlsxPath);

        options ??= new PdfToWorkbookOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(inputPdfPath, options.ResolveReadOptions());
        BuildWorkbook(doc, options).Save(outputXlsxPath);
    }

    private static WorkbookBuilder BuildWorkbook(PdfReaderDocument document, PdfToWorkbookOptions options)
    {
        (int startIdx, int endIdx) = options.ResolvePageRange(document.PageCount);
        var layouts = new List<PdfPageLayout>(Math.Max(0, endIdx - startIdx + 1));
        for (int i = startIdx; i <= endIdx; i++)
        {
            layouts.Add(PdfPageLayoutExtractor.Extract(document, document.Pages[i]));
        }

        var wb = new WorkbookBuilder();
        wb.WithMetadata(m => PdfLayoutGeometryHelper.CopyMetadata(document, m, options));

        if (layouts.Count == 0)
        {
            wb.AddSheet("Sheet1", _ => { });
            return wb;
        }

        string prefix = string.IsNullOrWhiteSpace(options.SheetNamePrefix) ? "Page " : options.SheetNamePrefix;

        if (options.OneSheetPerPage)
        {
            foreach (PdfPageLayout layout in layouts)
            {
                List<ExtractedSheetRow> rows = ExtractPageRows(layout, options);
                string sheetName = string.Create(CultureInfo.InvariantCulture, $"{prefix}{layout.PageNumber}");
                PdfPageLayout capturedLayout = layout;
                wb.AddSheet(sheetName, ws => PopulateWorksheet(ws, rows, capturedLayout.Images, capturedLayout.WidthPt, capturedLayout.HeightPt, options));
            }
        }
        else
        {
            var merged = new List<ExtractedSheetRow>();
            var mergedImages = new List<PdfLayoutImage>();
            double maxPageW = layouts[0].WidthPt;
            double firstPageH = layouts[0].HeightPt;
            for (int p = 0; p < layouts.Count; p++)
            {
                if (layouts[p].WidthPt > maxPageW) maxPageW = layouts[p].WidthPt;
                if (options.IncludeImages && layouts[p].Images.Count > 0)
                    mergedImages.AddRange(layouts[p].Images);
                List<ExtractedSheetRow> pageRows = ExtractPageRows(layouts[p], options);
                if (pageRows.Count == 0) continue;
                if (merged.Count > 0)
                {
                    merged.Add(new ExtractedSheetRow(0.0, [], IsHeaderCandidate: false));
                }
                merged.AddRange(pageRows);
            }

            string mergedName = prefix.Trim();
            if (string.IsNullOrEmpty(mergedName)) mergedName = "PDF Data";
            wb.AddSheet(mergedName, ws => PopulateWorksheet(ws, merged, mergedImages, maxPageW, firstPageH, options));
        }

        return wb;
    }

    private static List<ExtractedSheetRow> ExtractPageRows(PdfPageLayout layout, PdfToWorkbookOptions options)
    {
        var blocks = new List<(double TopPt, int Order, List<ExtractedSheetRow> Rows)>();
        int nextBlockOrder = 0;
        var consumedLines = new HashSet<int>();

        // 1. Bordered/filled table grids yield exact column/row boundaries and merged spans directly
        List<PdfDetectedGridTable> gridTables = PdfLayoutGeometryHelper.DetectGridTables(layout, consumedLines);
        foreach (PdfDetectedGridTable table in gridTables)
        {
            int firstNonEmpty = -1;
            int lastNonEmpty = -1;
            for (int r = 0; r < table.RowCount; r++)
            {
                bool rowHasText = false;
                for (int c = 0; c < table.ColumnCount; c++)
                {
                    if (!string.IsNullOrWhiteSpace(OoxmlXmlSecurity.StripInvalidXmlChars(table.Cells[r, c].Text)))
                    {
                        rowHasText = true;
                        break;
                    }
                }
                if (rowHasText)
                {
                    if (firstNonEmpty < 0) firstNonEmpty = r;
                    lastNonEmpty = r;
                }
            }

            if (firstNonEmpty < 0) continue;

            var tableRows = new List<ExtractedSheetRow>(lastNonEmpty - firstNonEmpty + 1);
            bool firstRowWasBanner = false;
            for (int r = firstNonEmpty; r <= lastNonEmpty; r++)
            {
                var cells = new List<ExtractedSheetCell>(table.ColumnCount);
                int nonEmptyOrigins = 0;
                int boldOrigins = 0;
                int nonNumericOrigins = 0;
                bool hasDistinctFill = false;

                for (int c = 0; c < table.ColumnCount; c++)
                {
                    PdfDetectedGridCell gc = table.Cells[r, c];
                    string text = OoxmlXmlSecurity.StripInvalidXmlChars(gc.Text);
                    int clampedRowSpan = gc.IsMergedContinuation ? 1 : Math.Min(gc.RowSpan, lastNonEmpty - r + 1);
                    if (!gc.IsMergedContinuation && !string.IsNullOrWhiteSpace(text))
                    {
                        nonEmptyOrigins++;
                        if (gc.IsBold) boldOrigins++;
                        if (!LooksNumericOrDate(text.AsSpan().Trim())) nonNumericOrigins++;
                    }
                    if (!string.IsNullOrEmpty(gc.FillColorHex) &&
                        !string.Equals(gc.FillColorHex, "FFFFFF", StringComparison.OrdinalIgnoreCase))
                    {
                        hasDistinctFill = true;
                    }

                    cells.Add(new ExtractedSheetCell(
                        text,
                        gc.IsBold,
                        gc.Alignment,
                        gc.ColSpan,
                        clampedRowSpan,
                        gc.IsMergedContinuation,
                        gc.FillColorHex,
                        gc.TextColorHex));
                }

                bool isFullWidthBanner =
                    table.ColumnCount >= 2 &&
                    nonEmptyOrigins == 1 &&
                    !cells[0].IsMergedContinuation &&
                    cells[0].ColSpan >= Math.Max(2, table.ColumnCount - 1) &&
                    !string.IsNullOrWhiteSpace(cells[0].Text);

                if (r == firstNonEmpty && isFullWidthBanner)
                {
                    firstRowWasBanner = true;
                }

                bool isHeaderCandidate;
                if (isFullWidthBanner)
                {
                    isHeaderCandidate = false;
                }
                else if (r == firstNonEmpty)
                {
                    isHeaderCandidate = table.FirstRowIsHeader;
                }
                else if (firstRowWasBanner && r == firstNonEmpty + 1)
                {
                    isHeaderCandidate = nonEmptyOrigins >= 2 &&
                        (boldOrigins >= (nonEmptyOrigins + 1) / 2 ||
                         (hasDistinctFill && nonNumericOrigins * 2 >= nonEmptyOrigins) ||
                         nonNumericOrigins == nonEmptyOrigins);
                }
                else
                {
                    isHeaderCandidate = false;
                }

                tableRows.Add(new ExtractedSheetRow(table.RowEdgesPt[r], cells, isHeaderCandidate, isFullWidthBanner));
            }

            if (tableRows.Count > 0)
            {
                blocks.Add((table.RowEdgesPt[firstNonEmpty], nextBlockOrder++, tableRows));
            }
        }

        // 2. Remaining text lines clustered by Y baseline and projected onto X column bands
        List<TextLineRow> freeRows = ClusterFreeLinesIntoRows(layout.Lines, consumedLines, options.RowToleranceMultiplier);
        if (freeRows.Count > 0)
        {
            List<ColumnBand> bands = BuildColumnBands(freeRows);
            int colCount = Math.Max(1, bands.Count);

            for (int rIdx = 0; rIdx < freeRows.Count; rIdx++)
            {
                TextLineRow row = freeRows[rIdx];
                string[] cellTexts = new string[colCount];
                bool[] cellBold = new bool[colCount];
                TextAlignment[] cellAlign = new TextAlignment[colCount];
                Array.Fill(cellTexts, string.Empty);

                if (row.Segments.Count == 1 && colCount > 1)
                {
                    PdfLayoutLine seg = row.Segments[0];
                    int targetCol = FindContainingSingleColumn(bands, seg);
                    cellTexts[targetCol] = OoxmlXmlSecurity.StripInvalidXmlChars(seg.Text);
                    cellBold[targetCol] = seg.IsBold;
                    cellAlign[targetCol] = seg.Alignment;
                }
                else
                {
                    foreach (PdfLayoutLine seg in row.Segments)
                    {
                        int col = FindBestColumnForSegment(bands, seg);
                        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(seg.Text);
                        cellTexts[col] = string.IsNullOrEmpty(cellTexts[col]) ? clean : $"{cellTexts[col]} {clean}";
                        cellBold[col] |= seg.IsBold;
                        cellAlign[col] = seg.Alignment;
                    }
                }

                // Trim trailing empty columns for clean row shape
                int lastNonEmpty = colCount - 1;
                while (lastNonEmpty >= 0 && string.IsNullOrEmpty(cellTexts[lastNonEmpty])) lastNonEmpty--;
                if (lastNonEmpty < 0) continue;

                var cells = new List<ExtractedSheetCell>(lastNonEmpty + 1);
                int boldCount = 0;
                int nonEmptyCount = 0;
                for (int c = 0; c <= lastNonEmpty; c++)
                {
                    if (!string.IsNullOrEmpty(cellTexts[c]))
                    {
                        nonEmptyCount++;
                        if (cellBold[c]) boldCount++;
                    }
                    cells.Add(new ExtractedSheetCell(cellTexts[c], cellBold[c], cellAlign[c]));
                }

                bool isHeaderCand = nonEmptyCount >= 2 && boldCount >= (nonEmptyCount + 1) / 2;
                blocks.Add((row.TopPt, nextBlockOrder++, [new ExtractedSheetRow(row.TopPt, cells, isHeaderCand)]));
            }
        }

        blocks.Sort(static (a, b) =>
        {
            int cmp = a.TopPt.CompareTo(b.TopPt);
            return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
        });

        var allRows = new List<ExtractedSheetRow>();
        foreach ((_, _, List<ExtractedSheetRow> blockRows) in blocks)
        {
            allRows.AddRange(blockRows);
        }

        return allRows;
    }

    private static List<TextLineRow> ClusterFreeLinesIntoRows(
        IReadOnlyList<PdfLayoutLine> lines,
        HashSet<int> consumed,
        double toleranceMultiplier)
    {
        double mult = Math.Clamp(toleranceMultiplier, 0.2, 1.5);
        var rows = new List<TextLineRow>();

        for (int i = 0; i < lines.Count; i++)
        {
            if (consumed.Contains(i)) continue;
            PdfLayoutLine line = lines[i];
            double tol = Math.Max(3.0, line.FontSizePt * mult);

            TextLineRow? matched = null;
            int matchIndex = -1;
            for (int r = rows.Count - 1; r >= 0; r--)
            {
                if (Math.Abs(rows[r].BaselinePt - line.BaselineTopDownPt) <= tol)
                {
                    matched = rows[r];
                    matchIndex = r;
                    break;
                }
            }

            if (matched is not null)
            {
                matched.Segments.Add(line);
                rows[matchIndex] = matched with
                {
                    TopPt = Math.Min(matched.TopPt, line.TopPt),
                    AvgFontPt = (matched.AvgFontPt + line.FontSizePt) * 0.5
                };
            }
            else
            {
                rows.Add(new TextLineRow(line.TopPt, line.BaselineTopDownPt, line.FontSizePt, [line]));
            }
        }

        foreach (TextLineRow r in CollectionsMarshal.AsSpan(rows))
        {
            r.Segments.Sort(static (a, b) => a.LeftPt.CompareTo(b.LeftPt));
        }

        return rows;
    }

    private static List<ColumnBand> BuildColumnBands(List<TextLineRow> rows)
    {
        // Project horizontal intervals from multi-column rows first so wide titles don't fuse columns
        var intervals = new List<(double Left, double Right)>();
        foreach (TextLineRow row in CollectionsMarshal.AsSpan(rows))
        {
            if (row.Segments.Count >= 2)
            {
                foreach (PdfLayoutLine seg in row.Segments)
                {
                    intervals.Add((seg.LeftPt, Math.Max(seg.LeftPt + 2.0, seg.RightPt)));
                }
            }
        }

        if (intervals.Count == 0)
        {
            foreach (TextLineRow row in CollectionsMarshal.AsSpan(rows))
            {
                foreach (PdfLayoutLine seg in row.Segments)
                {
                    intervals.Add((seg.LeftPt, Math.Max(seg.LeftPt + 2.0, seg.RightPt)));
                }
            }
        }

        if (intervals.Count == 0) return [new ColumnBand(0.0, 100.0)];

        intervals.Sort(static (a, b) => a.Left.CompareTo(b.Left));

        var bands = new List<ColumnBand>();
        double curLeft = intervals[0].Left;
        double curRight = intervals[0].Right;

        for (int i = 1; i < intervals.Count; i++)
        {
            (double l, double r) = intervals[i];
            if (l <= curRight + 4.0)
            {
                if (r > curRight) curRight = r;
            }
            else
            {
                bands.Add(new ColumnBand(curLeft, curRight));
                curLeft = l;
                curRight = r;
            }
        }

        bands.Add(new ColumnBand(curLeft, curRight));
        return bands;
    }

}
