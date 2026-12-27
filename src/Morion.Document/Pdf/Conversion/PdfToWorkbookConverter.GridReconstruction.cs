using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Pdf;

public static partial class PdfToWorkbookConverter
{
    private static int FindContainingSingleColumn(List<ColumnBand> bands, PdfLayoutLine seg)
    {
        int best = 0;
        double bestOverlap = 0.0;
        int overlapCount = 0;

        for (int i = 0; i < bands.Count; i++)
        {
            double ov = Math.Min(bands[i].MaxRightPt, seg.RightPt) - Math.Max(bands[i].MinLeftPt, seg.LeftPt);
            if (ov > 2.0)
            {
                overlapCount++;
                if (ov > bestOverlap) { bestOverlap = ov; best = i; }
            }
        }

        // Wide title spanning multiple columns anchors cleanly in Column 1
        return overlapCount == 1 ? best : 0;
    }

    private static int FindBestColumnForSegment(List<ColumnBand> bands, PdfLayoutLine seg)
    {
        int bestIdx = 0;
        double bestOverlap = -1.0;

        for (int i = 0; i < bands.Count; i++)
        {
            double ov = Math.Min(bands[i].MaxRightPt, seg.RightPt) - Math.Max(bands[i].MinLeftPt, seg.LeftPt);
            if (ov > bestOverlap)
            {
                bestOverlap = ov;
                bestIdx = i;
            }
        }

        if (bestOverlap > 0.0) return bestIdx;

        double bestDist = double.MaxValue;
        for (int i = 0; i < bands.Count; i++)
        {
            double d = Math.Abs(bands[i].CenterPt - seg.CenterXPt);
            if (d < bestDist) { bestDist = d; bestIdx = i; }
        }

        return bestIdx;
    }

    private static void PopulateWorksheet(
        WorksheetBuilder ws,
        List<ExtractedSheetRow> rows,
        IReadOnlyList<PdfLayoutImage> images,
        double pageWidthPt,
        double pageHeightPt,
        PdfToWorkbookOptions options)
    {
        bool hasImages = options.IncludeImages && images.Count > 0;
        if (rows.Count == 0 && !hasImages) return;

        int maxColCount = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Cells.Count > maxColCount) maxColCount = rows[i].Cells.Count;
        }

        int headerRowIdx = options.StyleHeaderRow ? DetectHeaderRowIndex(rows) : -1;
        var colMaxWidths = new Dictionary<int, double>();
        var mergedSlots = new HashSet<(int Row, int Col)>();

        for (int r = 0; r < rows.Count; r++)
        {
            int excelRow = r + 1;
            ExtractedSheetRow row = rows[r];
            bool isHeader = r == headerRowIdx;
            bool isBanner = row.IsFullWidthBanner;

            if (isBanner)
            {
                ws.RowHeight(excelRow, 26.0);
            }
            else if (isHeader)
            {
                ws.RowHeight(excelRow, 22.0);
            }

            for (int c = 0; c < row.Cells.Count; c++)
            {
                int excelCol = c + 1;
                ExtractedSheetCell item = row.Cells[c];

                if (item.IsMergedContinuation)
                {
                    if (isBanner || isHeader ||
                        (!string.IsNullOrEmpty(item.FillColorHex) &&
                         !string.Equals(item.FillColorHex, "FFFFFF", StringComparison.OrdinalIgnoreCase)))
                    {
                        ws.Cell(excelRow, excelCol, cell =>
                        {
                            cell.Border(SpreadsheetBorderStyle.Thin, DocumentFluentPalette.StrokeSubtle);
                            if (!string.IsNullOrEmpty(item.FillColorHex) &&
                                !string.Equals(item.FillColorHex, "FFFFFF", StringComparison.OrdinalIgnoreCase))
                            {
                                cell.Fill(item.FillColorHex);
                            }
                            else if (isBanner)
                            {
                                cell.Fill(DocumentFluentPalette.BrandPrimary);
                            }
                            else if (isHeader)
                            {
                                cell.Fill(DocumentFluentPalette.BrandPrimaryTint);
                            }
                        });
                    }
                    continue;
                }

                string text = item.Text;
                bool hasCustomFill = !string.IsNullOrEmpty(item.FillColorHex) &&
                                     !string.Equals(item.FillColorHex, "FFFFFF", StringComparison.OrdinalIgnoreCase);

                if (item.ColSpan > 1 || item.RowSpan > 1)
                {
                    int endRow = Math.Min(rows.Count, excelRow + item.RowSpan - 1);
                    int endCol = excelCol + item.ColSpan - 1;
                    bool overlaps = false;
                    for (int rr = excelRow; rr <= endRow && !overlaps; rr++)
                    {
                        for (int cc = excelCol; cc <= endCol; cc++)
                        {
                            if (mergedSlots.Contains((rr, cc))) { overlaps = true; break; }
                        }
                    }

                    if (!overlaps && (endRow > excelRow || endCol > excelCol))
                    {
                        for (int rr = excelRow; rr <= endRow; rr++)
                        {
                            for (int cc = excelCol; cc <= endCol; cc++)
                            {
                                mergedSlots.Add((rr, cc));
                            }
                        }
                        ws.MergeCells(excelRow, excelCol, endRow, endCol);
                    }
                }

                if (string.IsNullOrEmpty(text) && !isHeader && !isBanner && !hasCustomFill) continue;

                double displayWidth = PdfLayoutGeometryHelper.EstimateExcelDisplayWidth(text);
                ws.Cell(excelRow, excelCol, cell =>
                {
                    if (isBanner)
                    {
                        string bannerFill = hasCustomFill ? item.FillColorHex! : DocumentFluentPalette.BrandPrimary;
                        string bannerTextColor = !string.IsNullOrEmpty(item.TextColorHex)
                            ? item.TextColorHex
                            : (IsDarkHexColor(bannerFill) ? DocumentFluentPalette.TextOnBrand : DocumentFluentPalette.BrandPrimaryDark);

                        cell.Text(text)
                            .Bold()
                            .Fill(bannerFill)
                            .FontColor(bannerTextColor)
                            .VAlign(VerticalAlignment.Middle)
                            .Align(item.Alignment != TextAlignment.Left ? item.Alignment : TextAlignment.Center)
                            .Border(SpreadsheetBorderStyle.Thin, DocumentFluentPalette.StrokeSubtle);
                    }
                    else if (isHeader)
                    {
                        string hdrFill = hasCustomFill ? item.FillColorHex! : DocumentFluentPalette.BrandPrimaryTint;
                        string hdrTextColor = hasCustomFill && !string.IsNullOrEmpty(item.TextColorHex)
                            ? item.TextColorHex
                            : (IsDarkHexColor(hdrFill) ? DocumentFluentPalette.TextOnBrand : DocumentFluentPalette.BrandPrimaryDark);

                        cell.Text(text)
                            .Bold()
                            .Fill(hdrFill)
                            .FontColor(hdrTextColor)
                            .VAlign(VerticalAlignment.Middle)
                            .Border(SpreadsheetBorderStyle.Thin, DocumentFluentPalette.StrokeSubtle)
                            .BottomBorder(SpreadsheetBorderStyle.Medium, DocumentFluentPalette.BrandPrimary);
                        if (item.Alignment != TextAlignment.Left) cell.Align(item.Alignment);
                    }
                    else
                    {
                        ApplyTypedValue(cell, text, options.AutoDetectDataTypes, ref displayWidth);
                        cell.Border(SpreadsheetBorderStyle.Thin, DocumentFluentPalette.StrokeSubtle);
                        if (hasCustomFill) cell.Fill(item.FillColorHex!);
                        if (!string.IsNullOrEmpty(item.TextColorHex) &&
                            !string.Equals(item.TextColorHex, "000000", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(item.TextColorHex, "242424", StringComparison.OrdinalIgnoreCase))
                        {
                            cell.FontColor(item.TextColorHex);
                        }
                        if (item.IsBold) cell.Bold();
                        if (text.Contains('\n', StringComparison.Ordinal)) cell.WrapText();
                        if (item.Alignment != TextAlignment.Left) cell.Align(item.Alignment);
                    }
                });

                if (item.ColSpan > 1)
                {
                    double perColWidth = displayWidth / item.ColSpan;
                    for (int sc = 0; sc < item.ColSpan; sc++)
                    {
                        int targetCol = excelCol + sc;
                        if (!colMaxWidths.TryGetValue(targetCol, out double prevW) || perColWidth > prevW)
                        {
                            colMaxWidths[targetCol] = perColWidth;
                        }
                    }
                }
                else
                {
                    double widthContribution = row.Cells.Count == 1 && maxColCount >= 3
                        ? Math.Min(displayWidth, 24.0)
                        : displayWidth;
                    if (!colMaxWidths.TryGetValue(excelCol, out double prevW) || widthContribution > prevW)
                    {
                        colMaxWidths[excelCol] = widthContribution;
                    }
                }
            }
        }

        bool isLandscape = pageWidthPt > pageHeightPt || maxColCount > 6;
        ws.PageSetup(ps =>
        {
            if (isLandscape) ps.Landscape();
            else ps.Portrait();
            ps.FitToWidth(1, 0);
        });

        if (options.FreezeHeaderRow && headerRowIdx >= 0 && headerRowIdx <= 1)
        {
            ws.FreezePanes(headerRowIdx + 1, 0);
        }

        if (options.AutoFitColumns)
        {
            foreach (KeyValuePair<int, double> kvp in colMaxWidths)
            {
                ws.ColumnWidth(kvp.Key, Math.Clamp(kvp.Value + 3.5, 10.0, 42.0));
            }
        }

        if (hasImages)
        {
            int anchorRow = rows.Count > 0 ? rows.Count + 2 : 1;
            int colSpanHint = Math.Max(1, maxColCount);
            foreach (PdfLayoutImage img in images)
            {
                if (img.EncodedBytes.Length == 0) continue;
                int widthPx = Math.Clamp((int)Math.Round(img.WidthPt * (96.0 / 72.0)), 16, 1200);
                int heightPx = Math.Clamp((int)Math.Round(img.HeightPt * (96.0 / 72.0)), 16, 1200);
                int anchorCol = img.HasExplicitPlacement && pageWidthPt > 1.0
                    ? Math.Clamp((int)Math.Floor((img.LeftPt / pageWidthPt) * colSpanHint) + 1, 1, colSpanHint)
                    : 1;
                ws.AddImage(img.EncodedBytes, anchorCol, anchorRow, widthPx, heightPx);
                anchorRow += Math.Max(2, (int)Math.Ceiling(heightPx / 20.0)) + 1;
            }
        }
    }

    private static bool IsDarkHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 6) return false;
        if (!int.TryParse(hex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int r) ||
            !int.TryParse(hex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int g) ||
            !int.TryParse(hex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int b))
        {
            return false;
        }

        double luminance = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
        return luminance < 0.52;
    }

    private static int DetectHeaderRowIndex(List<ExtractedSheetRow> rows)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (!rows[i].IsFullWidthBanner && rows[i].IsHeaderCandidate) return i;
        }

        for (int i = 0; i < rows.Count; i++)
        {
            ExtractedSheetRow row = rows[i];
            if (row.IsFullWidthBanner || row.Cells.Count < 2) continue;

            int textCells = 0;
            int nonEmpty = 0;
            foreach (ExtractedSheetCell c in row.Cells)
            {
                if (c.IsMergedContinuation || string.IsNullOrWhiteSpace(c.Text)) continue;
                nonEmpty++;
                if (!LooksNumericOrDate(c.Text.AsSpan().Trim())) textCells++;
            }

            if (nonEmpty >= 2 && textCells * 2 >= nonEmpty && i < rows.Count - 1)
            {
                return i;
            }
        }

        return -1;
    }

    private static void ApplyTypedValue(
        SpreadsheetCellBuilder cell,
        string rawText,
        bool autoDetect,
        ref double displayWidth)
    {
        if (!autoDetect || string.IsNullOrWhiteSpace(rawText))
        {
            cell.Text(rawText);
            return;
        }

        ReadOnlySpan<char> trimmed = rawText.AsSpan().Trim();

        // 1. Boolean
        if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            cell.Boolean(true);
            displayWidth = Math.Max(displayWidth, 6.0);
            return;
        }

        if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            cell.Boolean(false);
            displayWidth = Math.Max(displayWidth, 7.0);
            return;
        }

        // 2. Percentage (e.g., "12.5%", "-4%")
        if (trimmed.Length >= 2 && trimmed[^1] == '%')
        {
            ReadOnlySpan<char> numPart = trimmed[..^1].Trim();
            if (TryParseCleanNumber(numPart, out double pctVal, out bool hasDecimals, out _))
            {
                cell.Number(pctVal / 100.0).NumberFormat(hasDecimals ? "0.0%" : "0%");
                displayWidth = Math.Max(displayWidth, trimmed.Length + 2.0);
                return;
            }
        }

        // 3. ISO / common date formats (checked before numbers so "2026-06-01" is typed as Date)
        if (trimmed.Length >= 8 && trimmed.Length <= 24 &&
            DateTime.TryParseExact(trimmed, SupportedDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt) &&
            dt.Year is >= 1900 and <= 2100)
        {
            cell.Date(dt);
            displayWidth = Math.Max(displayWidth, 12.0);
            return;
        }

        // 4. Plain, thousands-separated, accounting-parenthesized, or currency-prefixed number
        if (TryParseFormattedNumber(trimmed, out double numVal, out string? numberFormat))
        {
            cell.Number(numVal);
            if (!string.IsNullOrEmpty(numberFormat))
            {
                cell.NumberFormat(numberFormat);
            }
            displayWidth = Math.Max(displayWidth, trimmed.Length + 2.0);
            return;
        }

        cell.Text(rawText);
    }

    private static bool LooksNumericOrDate(ReadOnlySpan<char> trimmed)
    {
        if (trimmed.IsEmpty) return false;
        if (trimmed[^1] == '%' && TryParseCleanNumber(trimmed[..^1].Trim(), out _, out _, out _)) return true;
        if (TryParseFormattedNumber(trimmed, out _, out _)) return true;
        return trimmed.Length >= 8 && trimmed.Length <= 24 &&
               DateTime.TryParseExact(trimmed, SupportedDateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt) &&
               dt.Year is >= 1900 and <= 2100;
    }

    private static bool TryParseFormattedNumber(ReadOnlySpan<char> trimmed, out double value, out string? format)
    {
        value = 0.0;
        format = null;
        if (trimmed.IsEmpty) return false;

        bool negativeParens = trimmed.Length >= 3 && trimmed[0] == '(' && trimmed[^1] == ')';
        ReadOnlySpan<char> core = negativeParens ? trimmed[1..^1].Trim() : trimmed;

        string? currencySymbol = null;
        bool leadingMinus = false;
        if (core.Length > 1 && core[0] == '-')
        {
            leadingMinus = true;
            core = core[1..].TrimStart();
        }

        if (core.StartsWith("NT$", StringComparison.OrdinalIgnoreCase) ||
            core.StartsWith("US$", StringComparison.OrdinalIgnoreCase))
        {
            currencySymbol = core[..3].ToString();
            core = core[3..].TrimStart();
        }
        else if (core.Length >= 2 && CurrencyPrefixChars.Contains(core[0]))
        {
            currencySymbol = core[0].ToString();
            core = core[1..].TrimStart();
        }

        if (!TryParseCleanNumber(core, out double parsed, out bool hasDecimals, out bool hasThousands))
        {
            return false;
        }

        if (leadingMinus || negativeParens) parsed = -Math.Abs(parsed);
        value = parsed;

        if (!string.IsNullOrEmpty(currencySymbol))
        {
            string sym = currencySymbol == "$" ? "$" : $"\"{currencySymbol}\"";
            format = hasDecimals ? $"{sym}#,##0.00" : $"{sym}#,##0";
        }
        else if (hasThousands)
        {
            format = hasDecimals ? "#,##0.00" : "#,##0";
        }

        return true;
    }

    private static bool TryParseCleanNumber(
        ReadOnlySpan<char> span,
        out double value,
        out bool hasDecimals,
        out bool hasThousands)
    {
        value = 0.0;
        hasDecimals = false;
        hasThousands = false;
        if (span.IsEmpty || span.Length > 32) return false;

        // Preserve leading-zero identifiers (e.g., "00123", "010") as text
        ReadOnlySpan<char> unsigned = span[0] is '+' or '-' ? span[1..] : span;
        if (unsigned.Length >= 2 && unsigned[0] == '0' && char.IsAsciiDigit(unsigned[1]))
        {
            return false;
        }

        // Reject strings with embedded spaces or non-numeric symbols using SIMD SearchValues
        if (span.ContainsAnyExcept(AllowedNumberChars)) return false;
        hasDecimals = span.Contains('.');
        hasThousands = span.Contains(',');

        if (!double.TryParse(
            span,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture,
            out double parsed))
        {
            return false;
        }

        if (!double.IsFinite(parsed)) return false;
        value = parsed;
        return true;
    }
}
