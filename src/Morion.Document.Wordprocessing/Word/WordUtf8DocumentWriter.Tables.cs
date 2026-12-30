using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Morion.Document.Styling;

namespace Morion.Document.Word;

internal static partial class WordUtf8DocumentWriter
{
    private static void WriteTableUtf8(
        ref PooledUtf8XmlWriter w,
        WordTableBuilder table,
        WordDocumentBuilder doc,
        WordBuildContext? ctx)
    {
        if (HasVerticalMergesOrRichFeatures(table))
        {
            XElement fallbackTbl = WordTableXmlWriter.BuildTableElement(table, doc, ctx);
            fallbackTbl.SetAttributeValue(XmlnsW, W.NamespaceName);
            fallbackTbl.SetAttributeValue(XmlnsR, R.NamespaceName);
            fallbackTbl.SetAttributeValue(XmlnsWp, Wp.NamespaceName);
            w.WriteXElementFragment(fallbackTbl);
            return;
        }

        int colCount = ComputeSimpleColumnCount(table);
        int totalWidthTwips = Math.Max(480, (int)Math.Round(doc.PageSetup.ContentWidthTwips * (table.WidthPercentValue / 100.0)));
        Span<int> stackWidths = colCount <= 16 ? stackalloc int[16] : default;
        int[]? heapWidths = colCount > 16 ? new int[colCount] : null;
        Span<int> colWidths = heapWidths is not null ? heapWidths.AsSpan() : stackWidths[..colCount];
        ComputeColumnWidthsInto(table.ColumnPercents, colCount, totalWidthTwips, colWidths);

        w.WriteRaw("<w:tbl>"u8);
        WriteTablePropertiesUtf8(ref w, table, totalWidthTwips, doc.Theme);

        w.WriteRaw("<w:tblGrid>"u8);
        for (int c = 0; c < colCount; c++)
        {
            w.WriteRaw("<w:gridCol w:w=\""u8);
            w.WriteInt(colWidths[c]);
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("</w:tblGrid>"u8);

        List<WordTableRowBuilder> rows = table.Rows;
        WordTablePreset preset = table.Preset;
        OoxmlTheme? theme = doc.Theme;

        for (int rIdx = 0; rIdx < rows.Count; rIdx++)
        {
            WordTableRowBuilder row = rows[rIdx];
            w.WriteRaw(row.IsHeader
                ? "<w:tr><w:trPr><w:cantSplit/><w:tblHeader/></w:trPr>"u8
                : "<w:tr><w:trPr><w:cantSplit/></w:trPr>"u8);

            if (row.HasPlainCellsOnly)
            {
                string? rowFill = ResolveCellFill(preset, row, cell: null, rIdx, theme);
                bool defaultBold = row.IsHeader;
                string? defaultColor = row.IsHeader && preset == WordTablePreset.HeaderAccent
                    ? (theme?.Colors.TextOnPrimary ?? DocumentFluentPalette.TextOnBrand)
                    : null;
                int plainCount = row.PlainCellCount;
                for (int pCol = 0; pCol < colCount; pCol++)
                {
                    w.WriteRaw("<w:tc><w:tcPr><w:tcW w:w=\""u8);
                    w.WriteInt(colWidths[pCol]);
                    w.WriteRaw("\" w:type=\"dxa\"/>"u8);
                    if (!string.IsNullOrEmpty(rowFill))
                    {
                        w.WriteRaw("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\""u8);
                        w.WriteXmlAttrSanitized(rowFill);
                        w.WriteRaw("\"/>"u8);
                    }

                    if (pCol < plainCount)
                    {
                        w.WriteRaw("</w:tcPr><w:p><w:pPr><w:spacing w:after=\"0\"/></w:pPr>"u8);
                        WritePlainTextRunUtf8(ref w, row.GetPlainCell(pCol), defaultBold, defaultColor, defaultFontSizePt: null);
                        w.WriteRaw("</w:p></w:tc>"u8);
                    }
                    else
                    {
                        w.WriteRaw("</w:tcPr><w:p/></w:tc>"u8);
                    }
                }

                w.WriteRaw("</w:tr>"u8);
                continue;
            }

            List<WordTableCellBuilder> cells = row.Cells;
            int col = 0;
            int cellIdx = 0;
            while (col < colCount)
            {
                if (cellIdx < cells.Count)
                {
                    WordTableCellBuilder cell = cells[cellIdx++];
                    int span = Math.Min(cell.ColSpanValue, colCount - col);
                    int cellWidth = SumSpanWidths(colWidths, col, span);
                    string? fill = ResolveCellFill(preset, row, cell, rIdx, theme);
                    WriteTableCellUtf8(ref w, preset, row, cell, doc, cellWidth, span, fill, ctx);
                    col += span;
                }
                else
                {
                    string? fill = ResolveCellFill(preset, row, cell: null, rIdx, theme);
                    w.WriteRaw("<w:tc><w:tcPr><w:tcW w:w=\""u8);
                    w.WriteInt(colWidths[col]);
                    w.WriteRaw("\" w:type=\"dxa\"/>"u8);
                    if (!string.IsNullOrEmpty(fill))
                    {
                        w.WriteRaw("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\""u8);
                        w.WriteXmlAttrSanitized(fill);
                        w.WriteRaw("\"/>"u8);
                    }

                    w.WriteRaw("</w:tcPr><w:p/></w:tc>"u8);
                    col++;
                }
            }

            w.WriteRaw("</w:tr>"u8);
        }

        w.WriteRaw("</w:tbl>"u8);
    }

    private static void WriteTablePropertiesUtf8(
        ref PooledUtf8XmlWriter w,
        WordTableBuilder table,
        int totalWidthTwips,
        OoxmlTheme? theme)
    {
        w.WriteRaw("<w:tblPr><w:tblW w:w=\""u8);
        w.WriteInt(totalWidthTwips);
        w.WriteRaw("\" w:type=\"dxa\"/>"u8);

        if (table.Preset != WordTablePreset.Plain)
        {
            string subtleStroke = theme?.Colors.StrokeSubtle ?? DocumentFluentPalette.StrokeSubtle;
            string gridStroke = theme?.Colors.StrokeStrong ?? "BFBFBF";
            string borderColor = table.Preset switch
            {
                WordTablePreset.FluentCard or WordTablePreset.HeaderAccent => subtleStroke,
                WordTablePreset.Striped => subtleStroke,
                WordTablePreset.Grid => gridStroke,
                _ => "auto"
            };

            bool showSide = table.Preset is WordTablePreset.Grid or WordTablePreset.FluentCard;
            bool showInsideV = table.Preset == WordTablePreset.Grid;

            w.WriteRaw("<w:tblBorders>"u8);
            WriteTableBorderEdgeUtf8(ref w, "top"u8, active: true, borderColor);
            WriteTableBorderEdgeUtf8(ref w, "left"u8, active: showSide, borderColor);
            WriteTableBorderEdgeUtf8(ref w, "bottom"u8, active: true, borderColor);
            WriteTableBorderEdgeUtf8(ref w, "right"u8, active: showSide, borderColor);
            WriteTableBorderEdgeUtf8(ref w, "insideH"u8, active: true, borderColor);
            WriteTableBorderEdgeUtf8(ref w, "insideV"u8, active: showInsideV, borderColor);
            w.WriteRaw("</w:tblBorders>"u8);
        }

        w.WriteRaw("<w:tblLayout w:type=\"fixed\"/><w:tblCellMar><w:top w:w=\"90\" w:type=\"dxa\"/><w:left w:w=\"130\" w:type=\"dxa\"/><w:bottom w:w=\"90\" w:type=\"dxa\"/><w:right w:w=\"130\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr>"u8);
    }

    private static void WriteTableBorderEdgeUtf8(
        ref PooledUtf8XmlWriter w,
        ReadOnlySpan<byte> edgeName,
        bool active,
        string borderColor)
    {
        w.WriteRaw("<w:"u8);
        w.WriteRaw(edgeName);
        if (active)
        {
            w.WriteRaw(" w:val=\"single\" w:sz=\"4\" w:space=\"0\" w:color=\""u8);
            w.WriteXmlAttrSanitized(borderColor);
            w.WriteRaw("\"/>"u8);
        }
        else
        {
            w.WriteRaw(" w:val=\"none\" w:sz=\"0\" w:space=\"0\" w:color=\"auto\"/>"u8);
        }
    }

    private static void WriteTableCellUtf8(
        ref PooledUtf8XmlWriter w,
        WordTablePreset preset,
        WordTableRowBuilder row,
        WordTableCellBuilder cell,
        WordDocumentBuilder doc,
        int widthTwips,
        int colSpan,
        string? fillHex,
        WordBuildContext? ctx)
    {
        w.WriteRaw("<w:tc><w:tcPr><w:tcW w:w=\""u8);
        w.WriteInt(widthTwips);
        w.WriteRaw("\" w:type=\"dxa\"/>"u8);

        if (colSpan > 1)
        {
            w.WriteRaw("<w:gridSpan w:val=\""u8);
            w.WriteInt(colSpan);
            w.WriteRaw("\"/>"u8);
        }

        if (!string.IsNullOrEmpty(cell.BorderColorHex))
        {
            int sz = OoxmlUnits.PointsToEighthPoints(cell.BorderWidthPtValue);
            w.WriteRaw("<w:tcBorders>"u8);
            WriteCellCustomBorderUtf8(ref w, "top"u8, sz, cell.BorderColorHex);
            WriteCellCustomBorderUtf8(ref w, "left"u8, sz, cell.BorderColorHex);
            WriteCellCustomBorderUtf8(ref w, "bottom"u8, sz, cell.BorderColorHex);
            WriteCellCustomBorderUtf8(ref w, "right"u8, sz, cell.BorderColorHex);
            w.WriteRaw("</w:tcBorders>"u8);
        }

        if (!string.IsNullOrEmpty(fillHex))
        {
            w.WriteRaw("<w:shd w:val=\"clear\" w:color=\"auto\" w:fill=\""u8);
            w.WriteXmlAttrSanitized(fillHex);
            w.WriteRaw("\"/>"u8);
        }

        if (cell.PadTopPt.HasValue || cell.PadRightPt.HasValue || cell.PadBottomPt.HasValue || cell.PadLeftPt.HasValue)
        {
            w.WriteRaw("<w:tcMar>"u8);
            if (cell.PadTopPt.HasValue) WriteCellMarginEdgeUtf8(ref w, "top"u8, cell.PadTopPt.Value);
            if (cell.PadLeftPt.HasValue) WriteCellMarginEdgeUtf8(ref w, "left"u8, cell.PadLeftPt.Value);
            if (cell.PadBottomPt.HasValue) WriteCellMarginEdgeUtf8(ref w, "bottom"u8, cell.PadBottomPt.Value);
            if (cell.PadRightPt.HasValue) WriteCellMarginEdgeUtf8(ref w, "right"u8, cell.PadRightPt.Value);
            w.WriteRaw("</w:tcMar>"u8);
        }

        if (cell.VAlignment.HasValue)
        {
            ReadOnlySpan<byte> va = cell.VAlignment.Value switch
            {
                VerticalAlignment.Middle => "center"u8,
                VerticalAlignment.Bottom => "bottom"u8,
                _ => "top"u8
            };
            w.WriteRaw("<w:vAlign w:val=\""u8);
            w.WriteRaw(va);
            w.WriteRaw("\"/>"u8);
        }

        w.WriteRaw("</w:tcPr>"u8);

        bool defaultBold = cell.IsBold ?? row.IsHeader;
        string? defaultColor = cell.TextColorHex ?? (row.IsHeader && preset == WordTablePreset.HeaderAccent
            ? (doc.Theme?.Colors.TextOnPrimary ?? DocumentFluentPalette.TextOnBrand)
            : null);

        List<WordParagraphBuilder> paras = cell.Paragraphs;
        if (paras.Count == 0)
        {
            w.WriteRaw("<w:p/>"u8);
        }
        else
        {
            for (int i = 0; i < paras.Count; i++)
            {
                WordParagraphBuilder p = paras[i];
                if (!p.Alignment.HasValue && cell.Alignment.HasValue) p.Align(cell.Alignment.Value);
                if (!p.SpaceAfterPt.HasValue) p.SpacingAfterPt(0);
                WriteParagraphUtf8(ref w, p, doc, defaultBold, defaultColor, cell.FontSizePtValue, ctx);
            }
        }

        w.WriteRaw("</w:tc>"u8);
    }

    private static void WriteCellCustomBorderUtf8(ref PooledUtf8XmlWriter w, ReadOnlySpan<byte> edge, int sz, string color)
    {
        w.WriteRaw("<w:"u8);
        w.WriteRaw(edge);
        w.WriteRaw(" w:val=\"single\" w:sz=\""u8);
        w.WriteInt(sz);
        w.WriteRaw("\" w:space=\"0\" w:color=\""u8);
        w.WriteXmlAttrSanitized(color);
        w.WriteRaw("\"/>"u8);
    }

    private static void WriteCellMarginEdgeUtf8(ref PooledUtf8XmlWriter w, ReadOnlySpan<byte> edge, double pt)
    {
        w.WriteRaw("<w:"u8);
        w.WriteRaw(edge);
        w.WriteRaw(" w:w=\""u8);
        w.WriteInt(OoxmlUnits.PointsToTwips(pt));
        w.WriteRaw("\" w:type=\"dxa\"/>"u8);
    }

    private static bool HasVerticalMergesOrRichFeatures(WordTableBuilder table)
    {
        if (!string.IsNullOrEmpty(table.StyleIdValue) ||
            table.LookOptions is not null ||
            table.FloatingPositionOptions is not null ||
            table.AlignmentValue.HasValue ||
            table.IsBidiVisualValue ||
            table.CellSpacingPtValue.HasValue ||
            table.IndentPtValue.HasValue ||
            !string.IsNullOrEmpty(table.CaptionTextValue) ||
            !string.IsNullOrEmpty(table.DescriptionTextValue))
        {
            return true;
        }

        List<WordTableRowBuilder> rows = table.Rows;
        for (int r = 0; r < rows.Count; r++)
        {
            WordTableRowBuilder row = rows[r];
            if (row.HeightPtValue.HasValue)
            {
                return true;
            }

            if (row.HasPlainCellsOnly)
            {
                continue;
            }

            List<WordTableCellBuilder> cells = row.Cells;
            for (int c = 0; c < cells.Count; c++)
            {
                WordTableCellBuilder cell = cells[c];
                if (cell.RowSpanValue > 1 || cell.HasPerEdgeBorders || cell.HasNestedTables ||
                    cell.NoWrapValue || cell.FitTextValue || cell.TextDirectionValue.HasValue)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int ComputeSimpleColumnCount(WordTableBuilder table)
    {
        int maxCols = table.ColumnPercents?.Length ?? 0;
        List<WordTableRowBuilder> rows = table.Rows;
        for (int r = 0; r < rows.Count; r++)
        {
            WordTableRowBuilder row = rows[r];
            int col;
            if (row.HasPlainCellsOnly)
            {
                col = row.PlainCellCount;
            }
            else
            {
                List<WordTableCellBuilder> cells = row.Cells;
                col = 0;
                for (int c = 0; c < cells.Count; c++)
                {
                    col += cells[c].ColSpanValue;
                }
            }

            if (col > maxCols)
            {
                maxCols = col;
            }
        }

        return Math.Max(1, maxCols);
    }

    private static void ComputeColumnWidthsInto(
        double[]? pcts,
        int colCount,
        int totalWidthTwips,
        Span<int> widths)
    {
        if (pcts is { Length: > 0 })
        {
            double sum = 0;
            for (int c = 0; c < colCount; c++)
            {
                sum += c < pcts.Length && double.IsFinite(pcts[c]) && pcts[c] > 0 ? pcts[c] : (100.0 / colCount);
            }

            int assigned = 0;
            for (int c = 0; c < colCount; c++)
            {
                double pct = c < pcts.Length && double.IsFinite(pcts[c]) && pcts[c] > 0 ? pcts[c] : (100.0 / colCount);
                int width = c == colCount - 1
                    ? Math.Max(240, totalWidthTwips - assigned)
                    : Math.Max(240, (int)Math.Round(totalWidthTwips * (pct / sum)));
                widths[c] = width;
                assigned += width;
            }

            return;
        }

        int baseW = Math.Max(240, totalWidthTwips / colCount);
        int rem = totalWidthTwips - (baseW * colCount);
        for (int c = 0; c < colCount; c++)
        {
            widths[c] = baseW + (c == colCount - 1 ? rem : 0);
        }
    }

    private static int SumSpanWidths(ReadOnlySpan<int> widths, int startCol, int span)
    {
        int total = 0;
        for (int i = 0; i < span && startCol + i < widths.Length; i++)
        {
            total += widths[startCol + i];
        }

        return total;
    }

    private static string? ResolveCellFill(
        WordTablePreset preset,
        WordTableRowBuilder row,
        WordTableCellBuilder? cell,
        int rowIndex,
        OoxmlTheme? theme)
    {
        if (!string.IsNullOrEmpty(cell?.ShadingHex)) return cell.ShadingHex;
        if (!string.IsNullOrEmpty(row.RowShadingHex)) return row.RowShadingHex;
        if (row.IsHeader)
        {
            return preset switch
            {
                WordTablePreset.HeaderAccent => theme?.Colors.Primary ?? DocumentFluentPalette.BrandPrimary,
                WordTablePreset.FluentCard or WordTablePreset.Striped => theme?.Colors.PrimaryTint ?? DocumentFluentPalette.BrandPrimaryTint,
                WordTablePreset.Grid => theme?.Colors.Subtle ?? "F0F0F0",
                _ => null
            };
        }

        if (preset == WordTablePreset.Striped && (rowIndex & 1) == 1)
        {
            return theme?.Colors.Subtle ?? DocumentFluentPalette.SurfaceSubtle;
        }

        return null;
    }
}
