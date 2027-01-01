using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;
using Morion.Document.Styling;

namespace Morion.Document.Word;

internal static class WordTableXmlWriter
{
    private static readonly XNamespace W = WordStylesWriter.W;

    public static XElement BuildTableElement(
        WordTableBuilder table,
        WordDocumentBuilder doc,
        WordBuildContext? ctx = null,
        int? availableWidthTwips = null)
    {
        int colCount = ComputeLogicalColumnCount(table);
        int baseWidth = availableWidthTwips ?? doc.PageSetup.ContentWidthTwips;
        int totalWidthTwips = Math.Max(480, (int)Math.Round(baseWidth * (table.WidthPercentValue / 100.0)));
        int[] colWidths = ComputeColumnWidthsTwips(table, colCount, totalWidthTwips);

        var tbl = new XElement(W + "tbl");
        tbl.Add(BuildTableProperties(table, totalWidthTwips, doc.Theme));

        var grid = new XElement(W + "tblGrid");
        for (int c = 0; c < colCount; c++)
        {
            grid.Add(new XElement(W + "gridCol", new XAttribute(W + "w", colWidths[c].ToString(CultureInfo.InvariantCulture))));
        }
        tbl.Add(grid);

        EmitRowsWithVerticalMerges(tbl, table, doc, colCount, colWidths, ctx);
        return tbl;
    }

    private static int ComputeLogicalColumnCount(WordTableBuilder table)
    {
        int maxCols = table.ColumnPercents?.Length ?? 0;
        var activeRowSpans = new Dictionary<int, int>();

        foreach (WordTableRowBuilder row in table.Rows)
        {
            int col = 0;
            foreach (WordTableCellBuilder cell in row.Cells)
            {
                while (activeRowSpans.TryGetValue(col, out int remaining) && remaining > 0)
                {
                    col++;
                }

                if (cell.RowSpanValue > 1)
                {
                    for (int k = 0; k < cell.ColSpanValue; k++)
                    {
                        activeRowSpans[col + k] = cell.RowSpanValue;
                    }
                }

                col += cell.ColSpanValue;
            }

            while (activeRowSpans.TryGetValue(col, out int tail) && tail > 0)
            {
                col++;
            }

            if (col > maxCols)
            {
                maxCols = col;
            }

            var next = new Dictionary<int, int>();
            foreach (KeyValuePair<int, int> kvp in activeRowSpans)
            {
                if (kvp.Value > 1)
                {
                    next[kvp.Key] = kvp.Value - 1;
                }
            }
            activeRowSpans = next;
        }

        return Math.Max(1, maxCols);
    }

    private static int[] ComputeColumnWidthsTwips(WordTableBuilder table, int colCount, int totalWidthTwips)
    {
        int[] widths = new int[colCount];
        if (table.ColumnPercents is { Length: > 0 } pcts)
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
                int w = c == colCount - 1
                    ? Math.Max(240, totalWidthTwips - assigned)
                    : Math.Max(240, (int)Math.Round(totalWidthTwips * (pct / sum)));
                widths[c] = w;
                assigned += w;
            }
            return widths;
        }

        int baseW = Math.Max(240, totalWidthTwips / colCount);
        int rem = totalWidthTwips - baseW * colCount;
        for (int c = 0; c < colCount; c++)
        {
            widths[c] = baseW + (c == colCount - 1 ? rem : 0);
        }
        return widths;
    }

    private static XElement BuildTableProperties(WordTableBuilder table, int totalWidthTwips, OoxmlTheme? theme)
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
        bool showBorders = table.Preset != WordTablePreset.Plain;

        var tblPr = new XElement(W + "tblPr");

        if (!string.IsNullOrEmpty(table.StyleIdValue))
        {
            tblPr.Add(new XElement(W + "tblStyle", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(table.StyleIdValue))));
        }

        if (table.FloatingPositionOptions is { } fp)
        {
            var tblpPr = new XElement(W + "tblpPr",
                new XAttribute(W + "leftFromText", fp.LeftFromTextTwips.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "rightFromText", fp.RightFromTextTwips.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "topFromText", fp.TopFromTextTwips.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "bottomFromText", fp.BottomFromTextTwips.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "vertAnchor", fp.VerticalAnchor),
                new XAttribute(W + "horzAnchor", fp.HorizontalAnchor));
            if (!string.IsNullOrEmpty(fp.HorizontalAlignment))
            {
                tblpPr.Add(new XAttribute(W + "tblpXSpec", fp.HorizontalAlignment));
            }
            else if (fp.XTwips.HasValue)
            {
                tblpPr.Add(new XAttribute(W + "tblpX", fp.XTwips.Value.ToString(CultureInfo.InvariantCulture)));
            }

            if (!string.IsNullOrEmpty(fp.VerticalAlignment))
            {
                tblpPr.Add(new XAttribute(W + "tblpYSpec", fp.VerticalAlignment));
            }
            else if (fp.YTwips.HasValue)
            {
                tblpPr.Add(new XAttribute(W + "tblpY", fp.YTwips.Value.ToString(CultureInfo.InvariantCulture)));
            }

            tblPr.Add(tblpPr);
        }

        if (table.IsBidiVisualValue)
        {
            tblPr.Add(new XElement(W + "bidiVisual"));
        }

        tblPr.Add(new XElement(W + "tblW",
            new XAttribute(W + "w", totalWidthTwips.ToString(CultureInfo.InvariantCulture)),
            new XAttribute(W + "type", "dxa")));

        if (table.AlignmentValue.HasValue)
        {
            string jcVal = table.AlignmentValue.Value switch
            {
                TextAlignment.Center => "center",
                TextAlignment.Right => "right",
                _ => "left"
            };
            tblPr.Add(new XElement(W + "jc", new XAttribute(W + "val", jcVal)));
        }

        if (table.CellSpacingPtValue.HasValue)
        {
            tblPr.Add(new XElement(W + "tblCellSpacing",
                new XAttribute(W + "w", OoxmlUnits.PointsToTwips(table.CellSpacingPtValue.Value).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "type", "dxa")));
        }

        if (table.IndentPtValue.HasValue)
        {
            tblPr.Add(new XElement(W + "tblInd",
                new XAttribute(W + "w", OoxmlUnits.PointsToTwips(table.IndentPtValue.Value).ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "type", "dxa")));
        }

        if (showBorders)
        {
            string bVal = "single";
            string bSz = "4";
            string leftVal = (table.Preset == WordTablePreset.Grid || table.Preset == WordTablePreset.FluentCard) ? bVal : "none";
            string leftSz = leftVal == "none" ? "0" : bSz;
            string leftColor = leftVal == "none" ? "auto" : borderColor;
            string insideVVal = table.Preset == WordTablePreset.Grid ? bVal : "none";
            string insideVSz = insideVVal == "none" ? "0" : bSz;
            string insideVColor = insideVVal == "none" ? "auto" : borderColor;

            var borders = new XElement(W + "tblBorders",
                MakeBorder("top", bVal, bSz, borderColor),
                MakeBorder("left", leftVal, leftSz, leftColor),
                MakeBorder("bottom", bVal, bSz, borderColor),
                MakeBorder("right", leftVal, leftSz, leftColor),
                MakeBorder("insideH", bVal, bSz, borderColor),
                MakeBorder("insideV", insideVVal, insideVSz, insideVColor));

            tblPr.Add(borders);
        }

        tblPr.Add(new XElement(W + "tblLayout", new XAttribute(W + "type", "fixed")));
        tblPr.Add(new XElement(W + "tblCellMar",
            new XElement(W + "top", new XAttribute(W + "w", "90"), new XAttribute(W + "type", "dxa")),
            new XElement(W + "left", new XAttribute(W + "w", "130"), new XAttribute(W + "type", "dxa")),
            new XElement(W + "bottom", new XAttribute(W + "w", "90"), new XAttribute(W + "type", "dxa")),
            new XElement(W + "right", new XAttribute(W + "w", "130"), new XAttribute(W + "type", "dxa"))));

        if (table.LookOptions is { } look)
        {
            tblPr.Add(new XElement(W + "tblLook",
                new XAttribute(W + "val", look.ComputeHexMask()),
                new XAttribute(W + "firstRow", look.FirstRow ? "1" : "0"),
                new XAttribute(W + "lastRow", look.LastRow ? "1" : "0"),
                new XAttribute(W + "firstColumn", look.FirstColumn ? "1" : "0"),
                new XAttribute(W + "lastColumn", look.LastColumn ? "1" : "0"),
                new XAttribute(W + "noHBand", look.NoHorizontalBand ? "1" : "0"),
                new XAttribute(W + "noVBand", look.NoVerticalBand ? "1" : "0")));
        }

        if (!string.IsNullOrEmpty(table.CaptionTextValue))
        {
            tblPr.Add(new XElement(W + "tblCaption", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(table.CaptionTextValue))));
        }

        if (!string.IsNullOrEmpty(table.DescriptionTextValue))
        {
            tblPr.Add(new XElement(W + "tblDescription", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(table.DescriptionTextValue))));
        }

        return tblPr;
    }

    private static void EmitRowsWithVerticalMerges(
        XElement tbl,
        WordTableBuilder table,
        WordDocumentBuilder doc,
        int colCount,
        int[] colWidths,
        WordBuildContext? ctx)
    {
        var activeMerges = new Dictionary<int, (int RemainingRows, int ColSpan, string? Shading)>();

        for (int rIdx = 0; rIdx < table.Rows.Count; rIdx++)
        {
            WordTableRowBuilder row = table.Rows[rIdx];
            var tr = new XElement(W + "tr");
            var trPr = new XElement(W + "trPr", new XElement(W + "cantSplit"));
            if (row.HeightPtValue.HasValue)
            {
                string hRule = row.HeightRuleValue switch
                {
                    WordTableRowHeightRule.Exact => "exact",
                    WordTableRowHeightRule.Auto => "auto",
                    _ => "atLeast"
                };
                trPr.Add(new XElement(W + "trHeight",
                    new XAttribute(W + "val", OoxmlUnits.PointsToTwips(row.HeightPtValue.Value).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute(W + "hRule", hRule)));
            }

            if (row.IsHeader)
            {
                trPr.Add(new XElement(W + "tblHeader"));
            }
            tr.Add(trPr);

            int col = 0;
            int cellIdx = 0;
            while (col < colCount)
            {
                if (activeMerges.TryGetValue(col, out var spanInfo))
                {
                    int w = SumWidths(colWidths, col, spanInfo.ColSpan);
                    tr.Add(BuildMergedContinuationCell(w, spanInfo.ColSpan, spanInfo.Shading));
                    if (spanInfo.RemainingRows > 1)
                    {
                        activeMerges[col] = (spanInfo.RemainingRows - 1, spanInfo.ColSpan, spanInfo.Shading);
                    }
                    else
                    {
                        activeMerges.Remove(col);
                    }
                    col += spanInfo.ColSpan;
                    continue;
                }

                if (cellIdx < row.Cells.Count)
                {
                    WordTableCellBuilder cell = row.Cells[cellIdx++];
                    int maxAvailableSpan = colCount - col;
                    for (int k = 1; k < maxAvailableSpan; k++)
                    {
                        if (activeMerges.ContainsKey(col + k))
                        {
                            maxAvailableSpan = k;
                            break;
                        }
                    }

                    int span = Math.Min(cell.ColSpanValue, maxAvailableSpan);
                    int w = SumWidths(colWidths, col, span);
                    string? fill = ResolveCellFill(table.Preset, row, cell, rIdx, doc.Theme);
                    tr.Add(BuildTableCell(table.Preset, row, cell, doc, w, span, fill, ctx));

                    if (cell.RowSpanValue > 1)
                    {
                        activeMerges[col] = (cell.RowSpanValue - 1, span, fill);
                    }
                    col += span;
                }
                else
                {
                    tr.Add(BuildEmptyFillerCell(colWidths[col], ResolveCellFill(table.Preset, row, null, rIdx, doc.Theme)));
                    col++;
                }
            }

            tbl.Add(tr);
        }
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

        if (preset == WordTablePreset.Striped && rowIndex % 2 == 1)
        {
            return theme?.Colors.Subtle ?? DocumentFluentPalette.SurfaceSubtle;
        }

        return null;
    }

    private static XElement BuildTableCell(
        WordTablePreset preset,
        WordTableRowBuilder row,
        WordTableCellBuilder cell,
        WordDocumentBuilder doc,
        int widthTwips,
        int colSpan,
        string? fillHex,
        WordBuildContext? ctx)
    {
        var tcPr = new XElement(W + "tcPr",
            new XElement(W + "tcW",
                new XAttribute(W + "w", widthTwips.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "type", "dxa")));

        if (colSpan > 1)
        {
            tcPr.Add(new XElement(W + "gridSpan", new XAttribute(W + "val", colSpan.ToString(CultureInfo.InvariantCulture))));
        }

        if (cell.RowSpanValue > 1)
        {
            tcPr.Add(new XElement(W + "vMerge", new XAttribute(W + "val", "restart")));
        }

        if (!string.IsNullOrEmpty(cell.BorderColorHex) || cell.HasPerEdgeBorders)
        {
            WordBorderEdge? fallbackEdge = !string.IsNullOrEmpty(cell.BorderColorHex)
                ? new WordBorderEdge(WordBorderStyle.Single, cell.BorderColorHex, cell.BorderWidthPtValue)
                : null;
            var tcBorders = new XElement(W + "tcBorders");
            AddCellBorderEdge(tcBorders, "top", cell.TopBorderEdge ?? fallbackEdge);
            AddCellBorderEdge(tcBorders, "left", cell.LeftBorderEdge ?? fallbackEdge);
            AddCellBorderEdge(tcBorders, "bottom", cell.BottomBorderEdge ?? fallbackEdge);
            AddCellBorderEdge(tcBorders, "right", cell.RightBorderEdge ?? fallbackEdge);
            AddCellBorderEdge(tcBorders, "tl2br", cell.Tl2BrBorderEdge);
            AddCellBorderEdge(tcBorders, "tr2bl", cell.Tr2BlBorderEdge);
            if (tcBorders.HasElements)
            {
                tcPr.Add(tcBorders);
            }
        }

        if (!string.IsNullOrEmpty(fillHex))
        {
            tcPr.Add(new XElement(W + "shd",
                new XAttribute(W + "val", "clear"),
                new XAttribute(W + "color", "auto"),
                new XAttribute(W + "fill", fillHex)));
        }

        if (cell.NoWrapValue)
        {
            tcPr.Add(new XElement(W + "noWrap"));
        }

        if (cell.PadTopPt.HasValue || cell.PadRightPt.HasValue || cell.PadBottomPt.HasValue || cell.PadLeftPt.HasValue)
        {
            var tcMar = new XElement(W + "tcMar");
            if (cell.PadTopPt.HasValue) tcMar.Add(new XElement(W + "top", new XAttribute(W + "w", OoxmlUnits.PointsToTwips(cell.PadTopPt.Value).ToString(CultureInfo.InvariantCulture)), new XAttribute(W + "type", "dxa")));
            if (cell.PadLeftPt.HasValue) tcMar.Add(new XElement(W + "left", new XAttribute(W + "w", OoxmlUnits.PointsToTwips(cell.PadLeftPt.Value).ToString(CultureInfo.InvariantCulture)), new XAttribute(W + "type", "dxa")));
            if (cell.PadBottomPt.HasValue) tcMar.Add(new XElement(W + "bottom", new XAttribute(W + "w", OoxmlUnits.PointsToTwips(cell.PadBottomPt.Value).ToString(CultureInfo.InvariantCulture)), new XAttribute(W + "type", "dxa")));
            if (cell.PadRightPt.HasValue) tcMar.Add(new XElement(W + "right", new XAttribute(W + "w", OoxmlUnits.PointsToTwips(cell.PadRightPt.Value).ToString(CultureInfo.InvariantCulture)), new XAttribute(W + "type", "dxa")));
            tcPr.Add(tcMar);
        }

        if (cell.TextDirectionValue.HasValue)
        {
            tcPr.Add(new XElement(W + "textDirection",
                new XAttribute(W + "val", WordCompanionPartsXmlWriter.FormatCellTextDirection(cell.TextDirectionValue.Value))));
        }

        if (cell.FitTextValue)
        {
            tcPr.Add(new XElement(W + "tcFitText"));
        }

        if (cell.VAlignment.HasValue)
        {
            string va = cell.VAlignment.Value switch
            {
                VerticalAlignment.Middle => "center",
                VerticalAlignment.Bottom => "bottom",
                _ => "top"
            };
            tcPr.Add(new XElement(W + "vAlign", new XAttribute(W + "val", va)));
        }

        var tc = new XElement(W + "tc", tcPr);
        bool defaultBold = cell.IsBold ?? row.IsHeader;
        string? defaultColor = cell.TextColorHex ?? (row.IsHeader && preset == WordTablePreset.HeaderAccent
            ? (doc.Theme?.Colors.TextOnPrimary ?? DocumentFluentPalette.TextOnBrand)
            : null);

        if (cell.OrderedBlocks is { Count: > 0 } orderedBlocks)
        {
            int innerAvailWidth = Math.Max(480, widthTwips - 260);
            bool lastWasParagraph = false;
            for (int i = 0; i < orderedBlocks.Count; i++)
            {
                object block = orderedBlocks[i];
                if (block is WordParagraphBuilder p)
                {
                    if (!p.Alignment.HasValue && cell.Alignment.HasValue) p.Align(cell.Alignment.Value);
                    if (!p.SpaceAfterPt.HasValue) p.SpacingAfterPt(0);
                    tc.Add(WordXmlWriter.BuildParagraphElement(p, doc, defaultBold, defaultColor, cell.FontSizePtValue, ctx: ctx));
                    lastWasParagraph = true;
                }
                else if (block is WordTableBuilder nestedTable)
                {
                    tc.Add(BuildTableElement(nestedTable, doc, ctx, innerAvailWidth));
                    lastWasParagraph = false;
                }
            }

            if (!lastWasParagraph)
            {
                tc.Add(new XElement(W + "p"));
            }
        }
        else if (cell.Paragraphs.Count == 0)
        {
            tc.Add(new XElement(W + "p"));
        }
        else
        {
            foreach (WordParagraphBuilder p in cell.Paragraphs)
            {
                if (!p.Alignment.HasValue && cell.Alignment.HasValue) p.Align(cell.Alignment.Value);
                if (!p.SpaceAfterPt.HasValue) p.SpacingAfterPt(0);
                tc.Add(WordXmlWriter.BuildParagraphElement(p, doc, defaultBold, defaultColor, cell.FontSizePtValue, ctx: ctx));
            }
        }

        return tc;
    }

    private static void AddCellBorderEdge(XElement tcBorders, string edgeName, WordBorderEdge? edge)
    {
        if (edge is null)
        {
            return;
        }

        string sz = OoxmlUnits.PointsToEighthPoints(edge.WidthPt).ToString(CultureInfo.InvariantCulture);
        tcBorders.Add(WordOoxmlParityXmlWriter.MakeBorderElement(edgeName, edge.Style, sz, edge.ColorHex, edge.SpacePt));
    }

    private static XElement BuildMergedContinuationCell(int widthTwips, int colSpan, string? fillHex)
    {
        var tcPr = new XElement(W + "tcPr",
            new XElement(W + "tcW",
                new XAttribute(W + "w", widthTwips.ToString(CultureInfo.InvariantCulture)),
                new XAttribute(W + "type", "dxa")));
        if (colSpan > 1)
        {
            tcPr.Add(new XElement(W + "gridSpan", new XAttribute(W + "val", colSpan.ToString(CultureInfo.InvariantCulture))));
        }
        tcPr.Add(new XElement(W + "vMerge"));
        if (!string.IsNullOrEmpty(fillHex))
        {
            tcPr.Add(new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", fillHex)));
        }
        return new XElement(W + "tc", tcPr, new XElement(W + "p"));
    }

    private static XElement BuildEmptyFillerCell(int widthTwips, string? fillHex)
    {
        var tcPr = new XElement(W + "tcPr",
            new XElement(W + "tcW", new XAttribute(W + "w", widthTwips.ToString(CultureInfo.InvariantCulture)), new XAttribute(W + "type", "dxa")));
        if (!string.IsNullOrEmpty(fillHex))
        {
            tcPr.Add(new XElement(W + "shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", fillHex)));
        }
        return new XElement(W + "tc", tcPr, new XElement(W + "p"));
    }

    private static int SumWidths(int[] widths, int startCol, int span)
    {
        int total = 0;
        for (int i = 0; i < span && startCol + i < widths.Length; i++)
        {
            total += widths[startCol + i];
        }
        return total;
    }

    private static XElement MakeBorder(string edge, string val, string sz, string color) =>
        new(W + edge,
            new XAttribute(W + "val", val),
            new XAttribute(W + "sz", sz),
            new XAttribute(W + "space", "0"),
            new XAttribute(W + "color", color));
}
