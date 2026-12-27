using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Morion.Document.Word;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed, zero-dependency, NativeAOT-compatible PDF to editable Word (<c>.docx</c>) converter.
/// Preserves page geometry, inferred headings (<c>Heading1</c>–<c>Heading3</c>), logical paragraphs,
/// multi-column tables, horizontal rules, embedded PNG/JPEG images, CJK UTF-8 text, and page breaks.
/// </summary>
public static partial class PdfToWordConverter
{
    [GeneratedRegex(@"^\s*(?:[\u2022\u25CF\u25AA\u25E6\u2023\-\*]\s+)", RegexOptions.CultureInvariant)]
    private static partial Regex BulletPrefixRegex();

    [GeneratedRegex(@"^\s*(?:\d{1,3}[\.\)]\s+)", RegexOptions.CultureInvariant)]
    private static partial Regex NumberedPrefixRegex();

    private readonly record struct FlowItem(double TopPt, int Sequence, Action<WordDocumentBuilder> Emit);

    private sealed record TextRow(double TopPt, double BottomPt, double BaselinePt, double AvgFontSizePt, List<PdfLayoutLine> Segments);

    /// <summary>
    /// Converts a PDF file on disk into an editable Word (<c>.docx</c>) package in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.docx</c> package bytes.</returns>
    public static byte[] Convert(string pdfPath, PdfToWordOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        options ??= new PdfToWordOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfPath, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts an in-memory PDF byte array into an editable Word (<c>.docx</c>) package.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.docx</c> package bytes.</returns>
    public static byte[] Convert(byte[] pdfBytes, PdfToWordOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        options ??= new PdfToWordOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts a readable PDF stream into an editable Word (<c>.docx</c>) package.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The generated <c>.docx</c> package bytes.</returns>
    public static byte[] Convert(Stream pdfStream, PdfToWordOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfStream);
        options ??= new PdfToWordOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfStream, options.ResolveReadOptions());
        return Convert(doc, options);
    }

    /// <summary>
    /// Converts an already opened <see cref="PdfReaderDocument"/> into an editable Word (<c>.docx</c>) package.
    /// </summary>
    /// <param name="document">Opened PDF document reader instance.</param>
    /// <param name="options">Optional conversion settings.</param>
    /// <returns>The generated <c>.docx</c> package bytes.</returns>
    public static byte[] Convert(PdfReaderDocument document, PdfToWordOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        return BuildWordDocument(document, options ?? new PdfToWordOptions()).ToBytes();
    }

    /// <summary>
    /// Converts a PDF file on disk and saves the resulting editable Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC <c>.xml</c>)
    /// to <paramref name="outputDocxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputDocxPath">Destination Word file path.</param>
    /// <param name="options">Optional conversion settings.</param>
    public static void SaveAsWord(string inputPdfPath, string outputDocxPath, PdfToWordOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDocxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputDocxPath);

        options ??= new PdfToWordOptions();
        using PdfReaderDocument doc = PdfReaderDocument.Open(inputPdfPath, options.ResolveReadOptions());
        BuildWordDocument(doc, options).Save(outputDocxPath);
    }

    private static WordDocumentBuilder BuildWordDocument(PdfReaderDocument document, PdfToWordOptions options)
    {
        (int startIdx, int endIdx) = options.ResolvePageRange(document.PageCount);
        var layouts = new List<PdfPageLayout>(Math.Max(0, endIdx - startIdx + 1));
        for (int i = startIdx; i <= endIdx; i++)
        {
            layouts.Add(PdfPageLayoutExtractor.Extract(document, document.Pages[i]));
        }

        var word = new WordDocumentBuilder();
        word.WithMetadata(m => PdfLayoutGeometryHelper.CopyMetadata(document, m, options));

        var pageTables = new List<List<PdfDetectedGridTable>>(layouts.Count);
        var pageTableConsumed = new List<HashSet<int>>(layouts.Count);
        for (int i = 0; i < layouts.Count; i++)
        {
            var consumed = new HashSet<int>();
            List<PdfDetectedGridTable> tables = options.DetectTables
                ? PdfLayoutGeometryHelper.DetectGridTables(layouts[i], consumed)
                : [];
            pageTables.Add(tables);
            pageTableConsumed.Add(consumed);
        }

        double bodyFontPt = options.DefaultFontSizePt is > 4.0
            ? options.DefaultFontSizePt.Value
            : ComputeMedianBodyFontSize(layouts, pageTableConsumed);

        word.WithDefaultFont(options.EastAsiaFont, options.AsciiFont, bodyFontPt);

        double usableWidthIn = 6.57;
        if (options.PreservePageSetup && layouts.Count > 0)
        {
            usableWidthIn = ConfigurePageSetup(word, layouts);
        }

        if (layouts.Count == 0)
        {
            word.AddParagraph(string.Empty);
            return word;
        }

        bool emittedAnyBlock = false;
        for (int pageIdx = 0; pageIdx < layouts.Count; pageIdx++)
        {
            if (pageIdx > 0 && options.InsertPageBreaks)
            {
                word.AddPageBreak();
            }

            if (EmitPageContent(word, layouts[pageIdx], pageTables[pageIdx], pageTableConsumed[pageIdx], options, bodyFontPt, usableWidthIn))
            {
                emittedAnyBlock = true;
            }
        }

        if (!emittedAnyBlock)
        {
            word.AddParagraph(string.Empty);
        }

        return word;
    }

    private static double ConfigurePageSetup(WordDocumentBuilder word, List<PdfPageLayout> layouts)
    {
        PdfPageLayout first = layouts[0];
        double wIn = Math.Clamp(first.WidthPt / 72.0, 2.0, 22.0);
        double hIn = Math.Clamp(first.HeightPt / 72.0, 2.0, 22.0);

        double minLeftPt = double.MaxValue;
        double minRightPt = double.MaxValue;
        double minTopPt = double.MaxValue;
        double minBottomPt = double.MaxValue;
        bool hasContent = false;

        foreach (PdfPageLayout page in layouts)
        {
            foreach (PdfLayoutLine line in page.Lines)
            {
                hasContent = true;
                if (line.LeftPt >= 0.0 && line.LeftPt < minLeftPt) minLeftPt = line.LeftPt;
                double rightGap = page.WidthPt - line.RightPt;
                if (rightGap >= 0.0 && rightGap < minRightPt) minRightPt = rightGap;
                if (line.TopPt >= 0.0 && line.TopPt < minTopPt) minTopPt = line.TopPt;
                double bottomGap = page.HeightPt - line.BottomPt;
                if (bottomGap >= 0.0 && bottomGap < minBottomPt) minBottomPt = bottomGap;
            }
        }

        double mLeft = hasContent && minLeftPt < first.WidthPt * 0.35 ? Math.Clamp(minLeftPt / 72.0, 0.4, 1.4) : 0.85;
        double mRight = hasContent && minRightPt < first.WidthPt * 0.35 ? Math.Clamp(minRightPt / 72.0, 0.4, 1.4) : 0.85;
        double mTop = hasContent && minTopPt < first.HeightPt * 0.30 ? Math.Clamp(minTopPt / 72.0, 0.4, 1.4) : 0.85;
        double mBottom = hasContent && minBottomPt < first.HeightPt * 0.30 ? Math.Clamp(minBottomPt / 72.0, 0.4, 1.4) : 0.85;

        word.WithPageSetup(ps =>
        {
            ps.SizeInches(Math.Min(wIn, hIn), Math.Max(wIn, hIn));
            if (wIn > hIn) ps.Landscape();
            else ps.Portrait();
            ps.MarginsInches(mTop, mRight, mBottom, mLeft);
        });

        return Math.Max(1.5, wIn - mLeft - mRight);
    }

    private static double ComputeMedianBodyFontSize(List<PdfPageLayout> layouts, List<HashSet<int>> tableConsumedPerPage)
    {
        var proseSamples = new List<(double Size, int Weight)>();
        var allSamples = new List<(double Size, int Weight)>();
        int proseWeight = 0, allWeight = 0;

        for (int p = 0; p < layouts.Count; p++)
        {
            PdfPageLayout page = layouts[p];
            HashSet<int> tableLines = tableConsumedPerPage[p];
            for (int li = 0; li < page.Lines.Count; li++)
            {
                PdfLayoutLine line = page.Lines[li];
                int w = Math.Max(1, line.Text.Length);
                double rounded = Math.Round(line.FontSizePt * 2.0) * 0.5;
                allSamples.Add((rounded, w));
                allWeight += w;

                bool inMarginBand = line.TopPt < 48.0 || line.BottomPt > page.HeightPt - 48.0;
                bool tinyLabel = line.Text.Length <= 8 && line.WidthPt < page.WidthPt * 0.16;
                if (!tableLines.Contains(li) && !inMarginBand && !tinyLabel && line.FontSizePt >= 9.0)
                {
                    proseSamples.Add((rounded, w));
                    proseWeight += w;
                }
            }
        }

        List<(double Size, int Weight)> samples = proseSamples.Count >= 2 ? proseSamples : allSamples;
        int totalWeight = proseSamples.Count >= 2 ? proseWeight : allWeight;
        if (samples.Count == 0) return 10.5;
        samples.Sort(static (a, b) => a.Size.CompareTo(b.Size));

        int half = totalWeight / 2;
        int acc = 0;
        foreach ((double size, int weight) in samples)
        {
            acc += weight;
            if (acc >= half) return Math.Clamp(size, 7.5, 16.0);
        }

        return 10.5;
    }

    private static bool EmitPageContent(
        WordDocumentBuilder word,
        PdfPageLayout layout,
        List<PdfDetectedGridTable> gridTables,
        HashSet<int> consumedLines,
        PdfToWordOptions options,
        double bodyFontPt,
        double usableWidthIn)
    {
        var items = new List<FlowItem>();
        int seq = 0;
        var tableYSpans = new List<(double TopPt, double BottomPt)>();

        // 1. Grid-backed tables (bordered/shaded PDF tables)
        if (options.DetectTables)
        {
            foreach (PdfDetectedGridTable table in gridTables)
            {
                tableYSpans.Add((table.TopPt, table.BottomPt));
                PdfDetectedGridTable captured = table;
                items.Add(new FlowItem(table.TopPt, ++seq, w => EmitGridTable(w, captured, bodyFontPt)));
            }
        }

        // 2. Group remaining unconsumed lines into horizontal text rows
        var remainingRows = BuildTextRows(layout.Lines, consumedLines);

        // 3. Detect borderless multi-column tables and merge remaining single-column lines into paragraphs/headings
        int rowIdx = 0;
        while (rowIdx < remainingRows.Count)
        {
            if (options.DetectTables &&
                TryMatchBorderlessTable(remainingRows, rowIdx, out int endRowExclusive, out double[] colCenters))
            {
                List<TextRow> tableRows = remainingRows.GetRange(rowIdx, endRowExclusive - rowIdx);
                double tableTop = tableRows[0].TopPt;
                double tableBottom = tableRows[^1].BottomPt;
                tableYSpans.Add((tableTop, tableBottom));
                items.Add(new FlowItem(tableTop, ++seq, w => EmitBorderlessTable(w, tableRows, colCenters, bodyFontPt)));
                rowIdx = endRowExclusive;
                continue;
            }

            // Collect single-column/normal rows until the next borderless table block
            var paragraphLines = new List<PdfLayoutLine>();
            while (rowIdx < remainingRows.Count)
            {
                if (options.DetectTables &&
                    TryMatchBorderlessTable(remainingRows, rowIdx, out _, out _))
                {
                    break;
                }

                TextRow tr = remainingRows[rowIdx++];
                if (tr.Segments.Count == 1)
                {
                    paragraphLines.Add(tr.Segments[0]);
                }
                else
                {
                    // Single isolated multi-segment row (e.g. header left + right): join cleanly with spacing
                    paragraphLines.Add(MergeRowSegmentsToLine(tr.Segments));
                }
            }

            EmitParagraphBlocks(paragraphLines, bodyFontPt, options, items, ref seq);
        }

        // 4. Standalone horizontal rules outside detected table spans
        foreach (PdfLayoutRule rule in layout.Rules)
        {
            if (!rule.IsHorizontal || rule.LengthPt < layout.WidthPt * 0.42) continue;
            if (IsInsideAnySpan(rule.TopPt, tableYSpans, tolerancePt: 4.0)) continue;
            string colorHex = rule.ColorHex;
            items.Add(new FlowItem(rule.TopPt, ++seq, w => w.AddHorizontalRule(colorHex)));
        }

        // 5. Embedded raster images placed in vertical reading order
        if (options.IncludeImages)
        {
            foreach (PdfLayoutImage img in layout.Images)
            {
                PdfLayoutImage captured = img;
                double topPt = img.HasExplicitPlacement ? img.TopPt : layout.HeightPt;
                items.Add(new FlowItem(topPt, ++seq, w => EmitImage(w, captured, layout.WidthPt, usableWidthIn)));
            }
        }

        if (items.Count == 0) return false;

        items.Sort(static (a, b) =>
        {
            int c = a.TopPt.CompareTo(b.TopPt);
            return c != 0 ? c : a.Sequence.CompareTo(b.Sequence);
        });

        foreach (FlowItem item in CollectionsMarshal.AsSpan(items))
        {
            item.Emit(word);
        }

        return true;
    }

    private static List<TextRow> BuildTextRows(IReadOnlyList<PdfLayoutLine> lines, HashSet<int> consumed)
    {
        var rows = new List<TextRow>();
        for (int i = 0; i < lines.Count; i++)
        {
            if (consumed.Contains(i)) continue;
            PdfLayoutLine line = lines[i];
            double tol = Math.Max(3.5, line.FontSizePt * 0.45);

            if (rows.Count > 0 && Math.Abs(rows[^1].BaselinePt - line.BaselineTopDownPt) <= tol)
            {
                TextRow prev = rows[^1];
                prev.Segments.Add(line);
                rows[^1] = prev with
                {
                    TopPt = Math.Min(prev.TopPt, line.TopPt),
                    BottomPt = Math.Max(prev.BottomPt, line.BottomPt),
                    AvgFontSizePt = (prev.AvgFontSizePt + line.FontSizePt) * 0.5
                };
            }
            else
            {
                rows.Add(new TextRow(line.TopPt, line.BottomPt, line.BaselineTopDownPt, line.FontSizePt, [line]));
            }
        }

        foreach (TextRow r in CollectionsMarshal.AsSpan(rows))
        {
            r.Segments.Sort(static (a, b) => a.LeftPt.CompareTo(b.LeftPt));
        }

        return rows;
    }

    private static bool TryMatchBorderlessTable(
        List<TextRow> rows,
        int startIndex,
        out int endExclusive,
        out double[] colStarts)
    {
        endExclusive = startIndex;
        colStarts = [];
        if (startIndex + 1 >= rows.Count || rows[startIndex].Segments.Count < 2) return false;

        int end = startIndex;
        var allLefts = new List<double>();
        while (end < rows.Count && rows[end].Segments.Count >= 2)
        {
            if (end > startIndex)
            {
                double vGap = rows[end].TopPt - rows[end - 1].BottomPt;
                if (vGap > Math.Max(26.0, rows[end - 1].AvgFontSizePt * 2.5)) break;
            }

            foreach (PdfLayoutLine seg in rows[end].Segments)
            {
                allLefts.Add(seg.LeftPt);
            }
            end++;
        }

        if (end - startIndex < 2) return false;

        double[] clusters = PdfLayoutGeometryHelper.ClusterSortedCoordinates(allLefts, 22.0);
        if (clusters.Length < 2 || clusters.Length > 14) return false;

        // Verify at least 2 columns are consistently populated across multiple rows
        int[] colHits = new int[clusters.Length];
        for (int r = startIndex; r < end; r++)
        {
            var seenInRow = new HashSet<int>();
            foreach (PdfLayoutLine seg in rows[r].Segments)
            {
                int ci = FindNearestCluster(clusters, seg.LeftPt);
                if (seenInRow.Add(ci)) colHits[ci]++;
            }
        }

        int consistentCols = 0;
        foreach (int h in colHits)
        {
            if (h >= 2) consistentCols++;
        }

        if (consistentCols < 2) return false;
        endExclusive = end;
        colStarts = clusters;
        return true;
    }

    private static void EmitGridTable(WordDocumentBuilder word, PdfDetectedGridTable table, double bodyFontPt)
    {
        double totalW = Math.Max(1.0, table.RightPt - table.LeftPt);
        double[] colPcts = new double[table.ColumnCount];
        for (int c = 0; c < table.ColumnCount; c++)
        {
            double cw = Math.Max(10.0, table.ColumnEdgesPt[c + 1] - table.ColumnEdgesPt[c]);
            colPcts[c] = (cw / totalW) * 100.0;
        }

        word.AddTable(tbl =>
        {
            tbl.Style(WordTablePreset.FluentCard).ColumnWidthsPercent(colPcts);
            for (int r = 0; r < table.RowCount; r++)
            {
                int rowIndex = r;
                Action<WordTableRowBuilder> populateRow = row =>
                {
                    for (int c = 0; c < table.ColumnCount; c++)
                    {
                        PdfDetectedGridCell cell = table.Cells[rowIndex, c];
                        if (cell.IsMergedContinuation) continue;

                        row.AddCell(OoxmlXmlSecurity.StripInvalidXmlChars(cell.Text), cb =>
                        {
                            cb.FontSize(Math.Clamp(bodyFontPt - 0.5, 8.0, 11.0));
                            if (cell.ColSpan > 1) cb.ColSpan(cell.ColSpan);
                            if (cell.RowSpan > 1) cb.RowSpan(cell.RowSpan);
                            if (cell.IsBold || (table.FirstRowIsHeader && rowIndex == 0)) cb.Bold();
                            if (!string.IsNullOrEmpty(cell.FillColorHex) &&
                                !string.Equals(cell.FillColorHex, "FFFFFF", StringComparison.OrdinalIgnoreCase))
                            {
                                cb.Shading(cell.FillColorHex);
                            }
                            if (!string.IsNullOrEmpty(cell.TextColorHex)) cb.Color(cell.TextColorHex);
                            if (cell.Alignment != TextAlignment.Left) cb.Align(cell.Alignment);
                        });
                    }
                };

                if (table.FirstRowIsHeader && r == 0) tbl.AddHeaderRow(populateRow);
                else tbl.AddRow(populateRow);
            }
        });
    }

}
