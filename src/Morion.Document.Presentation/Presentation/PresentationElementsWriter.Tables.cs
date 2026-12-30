using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Presentation;

internal static partial class PresentationElementsWriter
{
    public static XElement BuildTable(
        SlideTableModel model,
        uint shapeId,
        PresentationThemeBuilder theme,
        OpcPackageWriter? pkg = null,
        string? slidePart = null,
        int totalSlides = 0)
    {
        SlideTableBuilder tbl = model.Table;
        int colCount = 0;
        foreach (string[] r in tbl.Rows)
        {
            if (r.Length > colCount) colCount = r.Length;
        }

        int rowCount = tbl.Rows.Count;
        if (tbl.MergeRanges is not null)
        {
            foreach (SlideTableMergeRange m in tbl.MergeRanges)
            {
                if (m.StartRow < rowCount && m.StartCol + m.ColSpan > colCount)
                {
                    colCount = m.StartCol + m.ColSpan;
                }
            }
        }

        colCount = Math.Max(1, colCount);

        long x = OoxmlUnits.InchesToEmu(model.XInches);
        long y = OoxmlUnits.InchesToEmu(model.YInches);
        long totalW = Math.Max(914400L, OoxmlUnits.InchesToEmu(model.WInches));
        long totalH = Math.Max(457200L, OoxmlUnits.InchesToEmu(model.HInches));
        long[] colWidths = ResolveTableColumnWidthsEmu(totalW, colCount, tbl.ColumnWidthPercents);
        long defaultRowH = Math.Max(320000L, totalH / Math.Max(1, tbl.Rows.Count));

        var tblGrid = new XElement(A + "tblGrid");
        for (int c = 0; c < colCount; c++)
        {
            tblGrid.Add(new XElement(A + "gridCol", new XAttribute("w", colWidths[c].ToString(CultureInfo.InvariantCulture))));
        }

        var tblPr = new XElement(A + "tblPr",
            new XAttribute("firstRow", tbl.FirstRowIsHeader ? "1" : "0"),
            new XAttribute("bandRow", tbl.BandRowFlag ? "1" : "0"));
        if (tbl.LastRowFlag) tblPr.Add(new XAttribute("lastRow", "1"));
        if (tbl.FirstColFlag) tblPr.Add(new XAttribute("firstCol", "1"));
        if (tbl.LastColFlag) tblPr.Add(new XAttribute("lastCol", "1"));
        if (tbl.BandColFlag) tblPr.Add(new XAttribute("bandCol", "1"));
        if (!string.IsNullOrEmpty(tbl.TableStyleGuid))
        {
            string safeStyleGuid = OoxmlXmlSecurity.StripInvalidXmlChars(tbl.TableStyleGuid);
            if (!string.IsNullOrEmpty(safeStyleGuid))
            {
                tblPr.Add(new XElement(A + "tableStyleId", safeStyleGuid));
            }
        }

        var aTbl = new XElement(A + "tbl", tblPr, tblGrid);
        int fieldCounter = 0;

        for (int rIdx = 0; rIdx < tbl.Rows.Count; rIdx++)
        {
            bool isHeader = tbl.FirstRowIsHeader && rIdx == 0;
            long rowH = tbl.RowHeightsInches is not null && tbl.RowHeightsInches.TryGetValue(rIdx, out double customRowHIn)
                ? Math.Max(127000L, OoxmlUnits.InchesToEmu(customRowHIn))
                : defaultRowH;

            var tr = new XElement(A + "tr", new XAttribute("h", rowH.ToString(CultureInfo.InvariantCulture)));
            for (int cIdx = 0; cIdx < colCount; cIdx++)
            {
                (int gridSpan, int rowSpan, bool hMerge, bool vMerge) = ResolveCellMergeState(tbl.MergeRanges, rIdx, cIdx, rowCount, colCount);
                SlideTableCellBuilder? cellOverride = null;
                tbl.CellOverrides?.TryGetValue((rIdx, cIdx), out cellOverride);

                bool isHighlighted = !isHeader && tbl.HighlightColumnIndex == cIdx;
                string defaultBgHex = isHeader
                    ? tbl.HeaderFillHex
                    : (isHighlighted ? tbl.HighlightColumnFillHex : (rIdx % 2 == 1 ? tbl.AlternateRowFillHex : tbl.BodyFillHex));
                string? bgHex = cellOverride is { ExplicitNoFill: true }
                    ? null
                    : (cellOverride?.FillColorHex ?? defaultBgHex);

                string defaultFgHex = isHeader
                    ? tbl.HeaderTextHex
                    : (bgHex is not null && isHighlighted && DocumentColor.GetContrastRatio(bgHex, tbl.TextColorHex) < 4.5
                        ? DocumentColor.PickContrastingTextColor(bgHex)
                        : tbl.TextColorHex);
                string fgHex = cellOverride?.TextColorHex ?? defaultFgHex;
                double cellFontPt = cellOverride?.FontSizePtValue ?? tbl.FontSizePtValue;
                bool cellBold = cellOverride?.BoldOverride ?? (isHeader || isHighlighted);
                bool cellItalic = cellOverride?.ItalicOverride ?? false;
                TextAlignment cellHAlign = cellOverride?.AlignmentOverride ?? TextAlignment.Left;
                string cellVAnchor = (cellOverride?.VerticalAlignmentOverride ?? VerticalAlignment.Middle) switch
                {
                    VerticalAlignment.Top => "t",
                    VerticalAlignment.Bottom => "b",
                    _ => "ctr"
                };

                XElement txBody;
                if (hMerge || vMerge)
                {
                    txBody = new XElement(A + "txBody",
                        new XElement(A + "bodyPr", new XAttribute("wrap", "square")),
                        new XElement(A + "lstStyle"),
                        new XElement(A + "p", new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"))));
                }
                else if (cellOverride?.RichParagraphs is { Count: > 0 } richParas)
                {
                    txBody = new XElement(A + "txBody",
                        new XElement(A + "bodyPr", new XAttribute("wrap", "square")),
                        new XElement(A + "lstStyle"));
                    foreach (SlideRichParagraphBuilder rp in richParas)
                    {
                        txBody.Add(PresentationAdvancedWriter.BuildRichParagraph(
                            rp, cellFontPt, fgHex, theme.BodyFontName, theme, pkg, slidePart, totalSlides, shapeId, ref fieldCounter));
                    }
                }
                else
                {
                    string val = cellOverride?.TextValue ?? (cIdx < tbl.Rows[rIdx].Length ? tbl.Rows[rIdx][cIdx] : string.Empty);
                    string clean = OoxmlXmlSecurity.StripInvalidXmlChars(val);
                    string lang = PresentationTypographyHelper.ResolveLanguageTag(clean);
                    string sz = OoxmlUnits.PointsToHundredthPoints(cellFontPt).ToString(CultureInfo.InvariantCulture);
                    var rPr = BuildRunPr(sz, cellBold, cellItalic, fgHex, theme.BodyFontName, theme.EastAsiaFontName, lang: lang, theme: theme, colorHint: SchemeColorHint.Text);

                    txBody = new XElement(A + "txBody",
                        new XElement(A + "bodyPr", new XAttribute("wrap", "square")),
                        new XElement(A + "lstStyle"),
                        new XElement(A + "p",
                            new XElement(A + "pPr",
                                new XAttribute("algn", ToDrawAlignment(cellHAlign)),
                                new XAttribute("eaLnBrk", "1"),
                                new XAttribute("hangingPunct", "1")),
                            new XElement(A + "r", rPr, BuildTextElement(clean)),
                            new XElement(A + "endParaRPr", new XAttribute("lang", lang), new XAttribute("sz", sz))));
                }

                var tcPr = new XElement(A + "tcPr",
                    new XAttribute("marL", "91440"),
                    new XAttribute("marR", "91440"),
                    new XAttribute("marT", "54864"),
                    new XAttribute("marB", "54864"),
                    new XAttribute("anchor", cellVAnchor),
                    MakeCellBorder("lnL", cellOverride?.LeftBorder, tbl.BorderColorHex, theme),
                    MakeCellBorder("lnR", cellOverride?.RightBorder, tbl.BorderColorHex, theme),
                    MakeCellBorder("lnT", cellOverride?.TopBorder, tbl.BorderColorHex, theme),
                    MakeCellBorder("lnB", cellOverride?.BottomBorder, tbl.BorderColorHex, theme));
                if (cellOverride?.DiagonalDownBorder is { } diagDown)
                {
                    tcPr.Add(MakeCellBorder("lnTlToBr", diagDown, tbl.BorderColorHex, theme));
                }

                if (cellOverride?.DiagonalUpBorder is { } diagUp)
                {
                    tcPr.Add(MakeCellBorder("lnBlToTr", diagUp, tbl.BorderColorHex, theme));
                }

                if (bgHex is not null)
                {
                    tcPr.Add(new XElement(A + "solidFill",
                        PresentationSchemeColorHelper.BuildColorElement(bgHex, theme, isHeader ? SchemeColorHint.Accent : SchemeColorHint.Surface)));
                }
                else
                {
                    tcPr.Add(new XElement(A + "noFill"));
                }

                var tc = new XElement(A + "tc");
                if (gridSpan > 1) tc.Add(new XAttribute("gridSpan", gridSpan.ToString(CultureInfo.InvariantCulture)));
                if (rowSpan > 1) tc.Add(new XAttribute("rowSpan", rowSpan.ToString(CultureInfo.InvariantCulture)));
                if (hMerge) tc.Add(new XAttribute("hMerge", "1"));
                if (vMerge) tc.Add(new XAttribute("vMerge", "1"));
                tc.Add(txBody, tcPr);
                tr.Add(tc);
            }

            aTbl.Add(tr);
        }

        XElement tblLocksEl = tbl.LocksOptions is { HasAny: true } tblLocks
            ? PresentationCompletenessXmlWriter.BuildLocksElement("graphicFrameLocks", tblLocks)
            : new XElement(A + "graphicFrameLocks", new XAttribute("noGrp", "1"));

        return new XElement(P + "graphicFrame",
            new XElement(P + "nvGraphicFramePr",
                new XElement(P + "cNvPr", new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)), new XAttribute("name", $"Table {shapeId}")),
                new XElement(P + "cNvGraphicFramePr", tblLocksEl),
                new XElement(P + "nvPr")),
            new XElement(P + "xfrm",
                new XElement(A + "off", new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)), new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                new XElement(A + "ext", new XAttribute("cx", totalW.ToString(CultureInfo.InvariantCulture)), new XAttribute("cy", totalH.ToString(CultureInfo.InvariantCulture)))),
            new XElement(A + "graphic",
                new XElement(A + "graphicData",
                    new XAttribute("uri", "http://schemas.openxmlformats.org/drawingml/2006/table"),
                    aTbl)));
    }

    private static (int GridSpan, int RowSpan, bool HMerge, bool VMerge) ResolveCellMergeState(
        List<SlideTableMergeRange>? merges,
        int row,
        int col,
        int rowCount,
        int colCount)
    {
        if (merges is null) return (1, 1, false, false);
        foreach (SlideTableMergeRange m in merges)
        {
            if (m.StartRow >= rowCount || m.StartCol >= colCount)
            {
                continue;
            }

            int effectiveRowSpan = Math.Min(m.RowSpan, rowCount - m.StartRow);
            int effectiveColSpan = Math.Min(m.ColSpan, colCount - m.StartCol);
            if (effectiveRowSpan < 1 || effectiveColSpan < 1)
            {
                continue;
            }

            if (row >= m.StartRow && row < m.StartRow + effectiveRowSpan &&
                col >= m.StartCol && col < m.StartCol + effectiveColSpan)
            {
                bool isFirstRow = row == m.StartRow;
                bool isFirstCol = col == m.StartCol;
                int gridSpan = isFirstCol ? effectiveColSpan : 1;
                int rowSpan = isFirstRow ? effectiveRowSpan : 1;
                return (gridSpan, rowSpan, !isFirstCol, !isFirstRow);
            }
        }

        return (1, 1, false, false);
    }

    private static long[] ResolveTableColumnWidthsEmu(
        long totalW,
        int colCount,
        IReadOnlyList<double>? percents)
    {
        var widths = new long[colCount];
        if (percents is { Count: > 0 })
        {
            double sum = 0.0;
            var weights = new double[colCount];
            for (int c = 0; c < colCount; c++)
            {
                double w = c < percents.Count && percents[c] > 0.0 ? percents[c] : (100.0 / colCount);
                weights[c] = w;
                sum += w;
            }

            if (sum > 0.0)
            {
                long used = 0;
                for (int c = 0; c < colCount - 1; c++)
                {
                    widths[c] = Math.Max(91440L, (long)Math.Round(totalW * (weights[c] / sum)));
                    used += widths[c];
                }

                widths[colCount - 1] = Math.Max(91440L, totalW - used);
                return widths;
            }
        }

        long equalW = totalW / colCount;
        for (int c = 0; c < colCount; c++)
        {
            widths[c] = c == colCount - 1 ? totalW - equalW * (colCount - 1) : equalW;
        }

        return widths;
    }

    private static XElement MakeCellBorder(string name, SlideTableCellBorder? cellBorder, string defaultColorHex, PresentationThemeBuilder? theme)
    {
        if (cellBorder is { IsNone: true })
        {
            return new XElement(A + name, new XElement(A + "noFill"));
        }

        string colorHex = cellBorder?.ColorHex ?? defaultColorHex;
        long widthEmu = cellBorder is not null ? OoxmlUnits.PointsToEmu(cellBorder.WidthPt) : 12700L;
        var ln = new XElement(A + name,
            new XAttribute("w", widthEmu.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("cap", "flat"),
            new XAttribute("cmpd", "sng"),
            new XAttribute("algn", "ctr"),
            new XElement(A + "solidFill", PresentationSchemeColorHelper.BuildColorElement(colorHex, theme, SchemeColorHint.General)));
        if (cellBorder is not null && cellBorder.DashStyle != DrawingLineDashStyle.Solid)
        {
            ln.Add(new XElement(A + "prstDash", new XAttribute("val", DrawingMlEnumMaps.ToDashString(cellBorder.DashStyle))));
        }

        return ln;
    }
}
