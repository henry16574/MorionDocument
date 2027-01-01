using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

internal static partial class PdfCanvasRenderer
{
    private readonly record struct PlacedTableCell(
        int RowIndex,
        int ColIndex,
        int ColSpan,
        int RowSpan,
        PdfTableCellBuilder Cell);

    internal static double RenderFlowTable(
        List<PdfPageCanvas> canvases,
        ref PdfPageCanvas c,
        PdfPageSize size,
        PdfMargins margins,
        DocumentBackgroundOptions? bg,
        DocumentWatermarkOptions? wm,
        PdfTableBuilder table,
        double cursorY,
        double maxY,
        double contentW,
        double? leftOverridePt = null,
        PdfTableMergeMetadata? mergeMeta = null,
        Func<PdfPageCanvas>? advancePage = null)
    {
        if (table.Rows.Count == 0) return cursorY;

        double leftX = leftOverridePt ?? margins.LeftPt;
        double tableW = contentW * (table.WidthPercentValue / 100.0);
        int maxCols = ComputeMaxColumns(table, out List<PlacedTableCell>[] placedByRow);
        double[] colWidths = ComputeTableColumnWidths(table, tableW, maxCols);
        double[] rowHeights = new double[table.Rows.Count];
        for (int r = 0; r < table.Rows.Count; r++)
            rowHeights[r] = MeasurePlacedRowHeight(table.Rows[r], placedByRow[r], colWidths);

        int headerRowCount = 0;
        while (headerRowCount < table.Rows.Count && table.Rows[headerRowCount].IsHeader)
            headerRowCount++;

        double headerTotalH = 0.0;
        for (int h = 0; h < headerRowCount; h++) headerTotalH += rowHeights[h];

        int rowIdx = 0;
        while (rowIdx < table.Rows.Count)
        {
            int startIdx = rowIdx;
            bool repeatHeader = startIdx > 0 && headerRowCount > 0;
            double avail = maxY - cursorY;
            double used = repeatHeader ? headerTotalH : 0.0;

            while (rowIdx < table.Rows.Count)
            {
                // Keep vertical-merge row groups together when they fit on one page
                int groupEnd = ComputeRowSpanGroupEnd(placedByRow, rowIdx, table.Rows.Count);
                double groupH = 0.0;
                for (int k = rowIdx; k < groupEnd; k++) groupH += rowHeights[k];

                if (used + groupH <= avail)
                {
                    used += groupH;
                    rowIdx = groupEnd;
                    continue;
                }

                // If a single vertical-merge group exceeds the full page, fall back to single-row stepping
                if (rowIdx == startIdx && cursorY <= c.BodyTopY + 2.0)
                {
                    if (used + rowHeights[rowIdx] <= avail || rowIdx == startIdx)
                    {
                        used += rowHeights[rowIdx];
                        rowIdx++;
                    }
                    else
                    {
                        break;
                    }
                }
                else
                {
                    break;
                }
            }

            if (rowIdx == startIdx)
            {
                c = advancePage is not null ? advancePage() : PushNewPage(canvases, size, margins, bg, wm);
                cursorY = c.BodyTopY;
                maxY = c.BodyBottomY;
                continue;
            }

            if (repeatHeader)
            {
                RenderTableSliceInternal(c, table, placedByRow, colWidths, rowHeights, leftX, cursorY, 0, headerRowCount, mergeMeta);
                cursorY += headerTotalH;
            }

            RenderTableSliceInternal(c, table, placedByRow, colWidths, rowHeights, leftX, cursorY, startIdx, rowIdx - startIdx, mergeMeta);
            for (int k = startIdx; k < rowIdx; k++) cursorY += rowHeights[k];

            if (rowIdx < table.Rows.Count)
            {
                c = advancePage is not null ? advancePage() : PushNewPage(canvases, size, margins, bg, wm);
                cursorY = c.BodyTopY;
                maxY = c.BodyBottomY;
            }
        }

        return cursorY + 8.0;
    }

    internal static void RenderTableSlice(
        PdfPageCanvas c,
        PdfTableBuilder table,
        double xPt,
        double yPt,
        double widthPt,
        int startRow,
        int rowCount,
        PdfTableMergeMetadata? mergeMeta = null,
        double? targetTotalHeightPt = null,
        double[]? explicitRowHeightsPt = null)
    {
        if (table.Rows.Count == 0) return;
        int maxCols = ComputeMaxColumns(table, out List<PlacedTableCell>[] placedByRow);
        double[] colWidths = ComputeTableColumnWidths(table, widthPt, maxCols);
        double[] rowHeights = new double[table.Rows.Count];
        for (int r = 0; r < table.Rows.Count; r++)
        {
            double measured = MeasurePlacedRowHeight(table.Rows[r], placedByRow[r], colWidths);
            double explicitH = explicitRowHeightsPt is not null && r < explicitRowHeightsPt.Length && explicitRowHeightsPt[r] > 0.0
                ? explicitRowHeightsPt[r]
                : 0.0;
            rowHeights[r] = Math.Max(measured, explicitH);
        }

        if (targetTotalHeightPt is > 0.0)
        {
            int endRow = Math.Min(table.Rows.Count, startRow + rowCount);
            double currentSum = 0.0;
            for (int r = startRow; r < endRow; r++) currentSum += rowHeights[r];
            if (currentSum > 0.0 && currentSum < targetTotalHeightPt.Value)
            {
                double scale = targetTotalHeightPt.Value / currentSum;
                for (int r = startRow; r < endRow; r++) rowHeights[r] *= scale;
            }
        }

        RenderTableSliceInternal(c, table, placedByRow, colWidths, rowHeights, xPt, yPt, startRow, rowCount, mergeMeta);
    }

    internal static double MeasureFullTableHeight(PdfTableBuilder table, double availWidthPt)
    {
        if (table.Rows.Count == 0) return 0.0;
        double tableW = availWidthPt * (table.WidthPercentValue / 100.0);
        int maxCols = ComputeMaxColumns(table, out List<PlacedTableCell>[] placedByRow);
        double[] colWidths = ComputeTableColumnWidths(table, tableW, maxCols);
        double total = 0.0;
        for (int r = 0; r < table.Rows.Count; r++)
            total += MeasurePlacedRowHeight(table.Rows[r], placedByRow[r], colWidths);
        return total + 8.0;
    }

    private static void RenderTableSliceInternal(
        PdfPageCanvas c,
        PdfTableBuilder table,
        List<PlacedTableCell>[] placedByRow,
        double[] colWidths,
        double[] rowHeights,
        double xPt,
        double yPt,
        int startRow,
        int rowCount,
        PdfTableMergeMetadata? mergeMeta)
    {
        int endRow = Math.Min(table.Rows.Count, startRow + rowCount);
        double[] rowTopY = new double[endRow - startRow + 1];
        rowTopY[0] = yPt;
        for (int r = startRow; r < endRow; r++)
            rowTopY[r - startRow + 1] = rowTopY[r - startRow] + rowHeights[r];

        double[] colLeftX = new double[colWidths.Length + 1];
        colLeftX[0] = xPt;
        for (int ci = 0; ci < colWidths.Length; ci++)
            colLeftX[ci + 1] = colLeftX[ci] + colWidths[ci];

        bool emitStruct = t_activeStructTree is not null;
        if (emitStruct) t_activeStructTree!.PushElement("Table", pageIndex: c.PageIndex);
        try
        {
        for (int r = startRow; r < endRow; r++)
        {
            PdfTableRowBuilder row = table.Rows[r];
            double curY = rowTopY[r - startRow];
            if (emitStruct) t_activeStructTree!.PushElement("TR", pageIndex: c.PageIndex);
            try
            {
            foreach (PlacedTableCell placed in placedByRow[r])
            {
                PdfTableCellBuilder cell = placed.Cell;
                int startCol = Math.Clamp(placed.ColIndex, 0, Math.Max(0, colWidths.Length - 1));
                int endCol = Math.Min(colWidths.Length, startCol + Math.Max(1, placed.ColSpan));
                double curX = colLeftX[startCol];
                double cellW = Math.Max(8.0, colLeftX[endCol] - curX);

                int spanRows = Math.Min(Math.Max(1, placed.RowSpan), endRow - r);
                double cellH = rowTopY[r - startRow + spanRows] - curY;

                string? fillHex = cell.ShadingHex ?? row.RowShadingHex ?? (table.Preset switch
                {
                    WordTablePreset.HeaderAccent => row.IsHeader ? DocumentFluentPalette.BrandPrimary : (r % 2 == 1 ? DocumentFluentPalette.SurfaceSubtle : null),
                    WordTablePreset.FluentCard => row.IsHeader ? DocumentFluentPalette.BrandPrimaryTint : (r % 2 == 0 ? DocumentFluentPalette.SurfaceCard : DocumentFluentPalette.SurfaceSubtle),
                    WordTablePreset.Striped => row.IsHeader ? DocumentFluentPalette.SurfaceCode : (r % 2 == 1 ? DocumentFluentPalette.SurfaceSubtle : null),
                    _ => row.IsHeader ? DocumentFluentPalette.SurfaceCode : null
                });

                if (emitStruct) PdfStructureTreeBuilder.BeginArtifact(c.Stream, "Layout");
                PdfWriterEngine.DrawRectTopDown(
                    c.Stream, c.HeightPt, curX, curY, cellW, cellH,
                    fillHex, cell.BorderColorHex ?? DocumentFluentPalette.StrokeSubtle, cell.BorderWidthPtValue, 0.0);

                if (mergeMeta is not null &&
                    mergeMeta.CellOverlays.TryGetValue((r, placed.ColIndex), out PdfTableCellVisualOverlay? overlay) &&
                    overlay.DataBarFraction > 0.0)
                {
                    double barPad = 2.0;
                    double barMaxW = Math.Max(2.0, cellW - barPad * 2.0);
                    double barW = Math.Clamp(overlay.DataBarFraction, 0.02, 1.0) * barMaxW;
                    double barH = Math.Max(4.0, cellH - barPad * 2.0);
                    string gs = c.RegisterOpacity(0.32);
                    c.Stream.Append(CultureInfo.InvariantCulture, $"q {gs} gs\n");
                    PdfWriterEngine.DrawRectTopDown(
                        c.Stream, c.HeightPt, curX + barPad, curY + barPad, barW, barH,
                        overlay.DataBarColorHex, null, 0.0, 1.5);
                    c.Stream.Append("/GS0 gs Q\n");
                }
                if (emitStruct) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);

                if (emitStruct) t_activeStructTree!.BeginLeafMcid(c.Stream, c.PageIndex, row.IsHeader ? "TH" : "TD");
                double fs = cell.FontSizePtValue ?? (row.IsHeader ? 9.5 : 9.0);
                bool bold = cell.IsBold ?? row.IsHeader;
                string textHex = cell.TextColorHex ?? (row.IsHeader && table.Preset == WordTablePreset.HeaderAccent ? DocumentFluentPalette.TextOnBrand : DocumentFluentPalette.TextPrimary);
                double padL = Math.Max(0.0, cell.PadLeftPt ?? 5.0);
                double padR = Math.Max(0.0, cell.PadRightPt ?? 5.0);
                double padT = Math.Max(0.0, cell.PadTopPt ?? 4.0);
                double padB = Math.Max(0.0, cell.PadBottomPt ?? 4.0);
                double innerW = Math.Max(10.0, cellW - padL - padR);
                List<string> lines = PdfWriterEngine.WrapText(ExtractCellText(cell), innerW, fs, bold ? PdfFontFamily.Bold : PdfFontFamily.Sans);
                double lh = fs * 1.25;
                double textBlockH = lines.Count * lh;
                double availInnerH = Math.Max(0.0, cellH - padT - padB);
                double ty = cell.VAlignment switch
                {
                    VerticalAlignment.Top => curY + padT,
                    VerticalAlignment.Bottom => curY + Math.Max(padT, cellH - textBlockH - padB),
                    _ => curY + padT + Math.Max(0.0, (availInnerH - textBlockH) * 0.5)
                };

                for (int li = 0; li < lines.Count; li++)
                {
                    double lineBaseY = ty + li * lh + fs * 0.85;
                    if (lineBaseY > curY + cellH + 1.0) break;
                    PdfWriterEngine.DrawAlignedLineTopDown(
                        c.Stream, c.HeightPt, lines[li], curX + padL, innerW, lineBaseY,
                        fs, bold ? PdfFontFamily.Bold : PdfFontFamily.Sans, textHex, cell.Alignment ?? TextAlignment.Left);
                }
                if (emitStruct) PdfStructureTreeBuilder.EndMarkedContent(c.Stream);
            }
            }
            finally
            {
                if (emitStruct) t_activeStructTree!.PopElement();
            }
        }
        }
        finally
        {
            if (emitStruct) t_activeStructTree!.PopElement();
        }
    }

    private static int ComputeMaxColumns(PdfTableBuilder table, out List<PlacedTableCell>[] placedByRow)
    {
        int rowCount = table.Rows.Count;
        placedByRow = new List<PlacedTableCell>[rowCount];
        var occupied = new HashSet<(int Row, int Col)>();
        int maxCols = 1;

        for (int r = 0; r < rowCount; r++)
        {
            var rowPlaced = new List<PlacedTableCell>(table.Rows[r].Cells.Count);
            placedByRow[r] = rowPlaced;
            int colCursor = 0;

            foreach (PdfTableCellBuilder cell in table.Rows[r].Cells)
            {
                while (occupied.Contains((r, colCursor))) colCursor++;
                int cSpan = Math.Max(1, cell.ColSpanValue);
                int rSpan = Math.Max(1, cell.RowSpanValue);

                rowPlaced.Add(new PlacedTableCell(r, colCursor, cSpan, rSpan, cell));
                for (int dr = 0; dr < rSpan && r + dr < rowCount; dr++)
                {
                    for (int dc = 0; dc < cSpan; dc++)
                        occupied.Add((r + dr, colCursor + dc));
                }

                colCursor += cSpan;
                if (colCursor > maxCols) maxCols = colCursor;
            }
        }

        return maxCols;
    }

    private static int ComputeRowSpanGroupEnd(List<PlacedTableCell>[] placedByRow, int startRow, int totalRows)
    {
        int end = startRow + 1;
        for (int r = startRow; r < end && r < totalRows; r++)
        {
            foreach (PlacedTableCell cell in placedByRow[r])
            {
                if (cell.RowSpan > 1)
                {
                    int target = Math.Min(totalRows, r + cell.RowSpan);
                    if (target > end) end = target;
                }
            }
        }
        return end;
    }

    private static double[] ComputeTableColumnWidths(PdfTableBuilder table, double totalW, int maxCols)
    {
        var widths = new double[maxCols];
        if (table.ColumnPercents is { Length: > 0 } pcts)
        {
            double sum = 0.0;
            for (int i = 0; i < maxCols; i++)
            {
                widths[i] = i < pcts.Length ? Math.Max(1.0, pcts[i]) : 10.0;
                sum += widths[i];
            }
            for (int i = 0; i < maxCols; i++) widths[i] = totalW * (widths[i] / sum);
            return widths;
        }

        Array.Fill(widths, totalW / maxCols);
        return widths;
    }

    private static double MeasurePlacedRowHeight(PdfTableRowBuilder row, List<PlacedTableCell> placed, double[] colWidths)
    {
        double maxH = 20.0;
        foreach (PlacedTableCell item in placed)
        {
            PdfTableCellBuilder cell = item.Cell;
            double cellW = 0.0;
            for (int s = 0; s < item.ColSpan && item.ColIndex + s < colWidths.Length; s++)
                cellW += colWidths[item.ColIndex + s];
            if (cellW <= 0.0) cellW = 60.0;

            double fs = cell.FontSizePtValue ?? (row.IsHeader ? 9.5 : 9.0);
            bool bold = cell.IsBold ?? row.IsHeader;
            double padL = Math.Max(0.0, cell.PadLeftPt ?? 5.0);
            double padR = Math.Max(0.0, cell.PadRightPt ?? 5.0);
            double padT = Math.Max(0.0, cell.PadTopPt ?? 4.0);
            double padB = Math.Max(0.0, cell.PadBottomPt ?? 4.0);
            List<string> lines = PdfWriterEngine.WrapText(
                ExtractCellText(cell),
                Math.Max(10.0, cellW - padL - padR),
                fs,
                bold ? PdfFontFamily.Bold : PdfFontFamily.Sans);

            double needed = lines.Count * (fs * 1.25) + padT + padB;
            if (item.RowSpan > 1) needed /= item.RowSpan;
            maxH = Math.Max(maxH, needed);
        }
        return maxH;
    }

    private static string ExtractCellText(PdfTableCellBuilder cell)
    {
        if (cell.ParagraphTexts.Count == 0) return string.Empty;
        if (cell.ParagraphTexts.Count == 1) return cell.ParagraphTexts[0];
        var sb = new StringBuilder();
        foreach (string p in cell.ParagraphTexts)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(p);
        }
        return sb.ToString();
    }
}
