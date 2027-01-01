using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Pdf;

/// <summary>
/// High-fidelity SpreadsheetML (<c>.xlsx/.xltx</c>) to PDF export helper supporting
/// <c>cols/col</c> proportional column width scaling, <c>cellXfs</c> styles/alignment/wrapText,
/// automatic numeric right-alignment, <c>mergeCells</c> spans, conditional formatting
/// (<c>cellIs</c>, 2/3-stop <c>colorScale</c>, and <c>dataBar</c> visual indicators),
/// and worksheet <c>pageSetup</c> print orientation / paper size / fit-to-page hints.
/// </summary>
internal static partial class OoxmlSpreadsheetPdfHelper
{
    private readonly record struct DxfFormat(string? FillHex, string? FontColorHex, bool Bold);

    private readonly record struct CellXfStyle(
        string? FillHex,
        string? FontColorHex,
        bool Bold,
        TextAlignment? HorizontalAlign,
        VerticalAlignment? VerticalAlign,
        bool WrapText,
        int NumFmtId);

    private readonly record struct CellData(string Text, double? NumericValue, bool IsNumeric, bool IsBoolean, int StyleIndex);

    private sealed class CellStyleOverride
    {
        public string? FillHex { get; set; }
        public string? FontColorHex { get; set; }
        public bool Bold { get; set; }
        public PdfTableCellVisualOverlay? Overlay { get; set; }
    }

    public static void ExportWorkbook(
        PdfDocumentBuilder pdf,
        Dictionary<string, XDocument> xmlDocs,
        Dictionary<string, byte[]> binParts,
        OoxmlPdfExportOptions options)
    {
        XDocument wb = xmlDocs["xl/workbook.xml"];
        bool isDate1904 = ParseXsdBoolDefaultFalse((string?)Desc(wb.Root, "workbookPr")?.Attribute("date1904"));
        List<string> sharedStrings = xmlDocs.TryGetValue("xl/sharedStrings.xml", out XDocument? sst) && sst.Root is not null
            ? Els(sst.Root, "si").Select(ExtractSpreadsheetStringText).ToList()
            : [];
        (List<DxfFormat> dxfs, List<CellXfStyle> cellXfs, Dictionary<int, string> customNumFmts) = ParseStyles(xmlDocs);
        Dictionary<string, (string Type, string Target)> wbRels = OoxmlPdfExporter.LoadPartRels(xmlDocs, "xl/workbook.xml");

        var resolvedSheets = new List<(string Name, string PartPath, XDocument WsDoc)>();
        foreach (XElement sheet in wb.Descendants().Where(e => e.Name.LocalName == "sheet"))
        {
            string name = (string?)sheet.Attribute("name") ?? "Sheet";
            string? rid = Attr(sheet, "id");
            if (string.IsNullOrEmpty(rid) || !wbRels.TryGetValue(rid, out var shRel) || !xmlDocs.TryGetValue(shRel.Target, out XDocument? wsDoc))
                continue;
            resolvedSheets.Add((name, shRel.Target, wsDoc));
        }

        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue>? evaluatedFormulas =
            EvaluateWorkbookFormulasForPdf(resolvedSheets, sharedStrings, isDate1904);

        foreach ((string name, string partPath, XDocument wsDoc) in resolvedSheets)
        {
            Dictionary<string, (string Type, string Target)> wsRels = OoxmlPdfExporter.LoadPartRels(xmlDocs, partPath);
            Dictionary<(int Row, int Col), CellData> cellMap = ExtractSpreadsheetCells(
                wsDoc, name, sharedStrings, cellXfs, customNumFmts, isDate1904, evaluatedFormulas,
                options.MaxSpreadsheetRowsPerSheet, out List<int> orderedRows, out int maxCols);
            int maxRowBound = orderedRows.Count > 0 ? orderedRows[^1] : 0;
            Dictionary<(int Row, int Col), CellStyleOverride> cfStyles = EvaluateConditionalFormatting(wsDoc, cellMap, dxfs, maxRowBound, maxCols);
            Dictionary<(int Row, int Col), (int RowSpan, int ColSpan)> mergeOrigins = ParseMergedCells(wsDoc, orderedRows, maxCols, out HashSet<(int Row, int Col)> mergeCovered);
            double[] colWidthPercents = ComputeColumnWidthPercents(wsDoc, cellMap, cellXfs, maxCols);
            PdfPageSize sheetPageSize = ResolveSheetPageSize(wsDoc, maxCols, options, out bool fitToWidth);

            pdf.AddPage(sheetPageSize, page =>
            {
                string? wmText = ParseHeaderWatermarkText(Desc(wsDoc.Root, "oddHeader")?.Value);
                if (options.IncludeWatermarks && !string.IsNullOrWhiteSpace(wmText))
                {
                    page.Watermark(wmText);
                }

                string? picRid = Attr(Desc(wsDoc.Root, "picture"), "id");
                if (options.IncludeBackgrounds && !string.IsNullOrEmpty(picRid) && wsRels.TryGetValue(picRid, out var picRel) && binParts.TryGetValue(picRel.Target, out byte[]? bgImg))
                    page.BackgroundImage(bgImg, 0.25);

                string? tabHex = (string?)Desc(wsDoc.Root, "tabColor")?.Attribute("rgb");
                page.AddHeading(name, 1, !string.IsNullOrWhiteSpace(tabHex) && tabHex.Length >= 6 ? tabHex[^6..] : null);

                if (orderedRows.Count > 0)
                {
                    double cellFontPt = fitToWidth && maxCols > 8
                        ? Math.Clamp(74.0 / maxCols, 6.2, 8.5)
                        : (maxCols > 9 ? 7.8 : 9.0);
                    double cellPadX = maxCols > 8 ? 3.0 : 5.0;

                    var table = new PdfTableBuilder()
                        .Style(WordTablePreset.FluentCard)
                        .ColumnWidthsPercent(colWidthPercents);
                    var mergeMeta = new PdfTableMergeMetadata();

                    for (int ri = 0; ri < orderedRows.Count; ri++)
                    {
                        int excelRow = orderedRows[ri];
                        bool isHeader = ri == 0;
                        Action<PdfTableRowBuilder> buildRow = row =>
                        {
                            for (int col = 1; col <= maxCols; col++)
                            {
                                if (mergeCovered.Contains((excelRow, col))) continue;

                                cellMap.TryGetValue((excelRow, col), out CellData data);
                                string text = data.Text ?? string.Empty;
                                CellXfStyle? xf = data.StyleIndex >= 0 && data.StyleIndex < cellXfs.Count ? cellXfs[data.StyleIndex] : null;
                                cfStyles.TryGetValue((excelRow, col), out CellStyleOverride? cf);
                                mergeOrigins.TryGetValue((excelRow, col), out (int RowSpan, int ColSpan) span);

                                if (cf?.Overlay is not null)
                                    mergeMeta.CellOverlays[(ri, col - 1)] = cf.Overlay;

                                TextAlignment align = xf?.HorizontalAlign
                                    ?? (isHeader ? TextAlignment.Left
                                    : (data.IsNumeric ? TextAlignment.Right
                                    : (data.IsBoolean ? TextAlignment.Center : TextAlignment.Left)));

                                string? fillHex = cf?.FillHex ?? xf?.FillHex;
                                string? fontHex = cf?.FontColorHex ?? xf?.FontColorHex;
                                bool isBold = (cf?.Bold ?? false) || (xf?.Bold ?? false) || isHeader;

                                int nlIdx = text.IndexOf('\n');
                                bool wrapMultiLine = nlIdx >= 0 && xf?.WrapText == true;
                                string initialCellText = nlIdx < 0
                                    ? text
                                    : (wrapMultiLine
                                        ? string.Empty
                                        : (xf?.WrapText == false
                                            ? text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ')
                                            : text));

                                row.AddCell(initialCellText, cell =>
                                {
                                    if (wrapMultiLine)
                                    {
                                        AppendWrappedParagraphLines(cell, text);
                                    }

                                    if (span.ColSpan > 1) cell.ColSpan(span.ColSpan);
                                    if (span.RowSpan > 1) cell.RowSpan(span.RowSpan);
                                    cell.FontSize(isHeader ? Math.Max(cellFontPt, 8.2) : cellFontPt)
                                        .Align(align)
                                        .PaddingPt(3.5, cellPadX, 3.5, cellPadX);
                                    if (xf?.VerticalAlign is { } va) cell.VerticalAlign(va);
                                    if (fillHex is not null) cell.Shading(fillHex);
                                    if (fontHex is not null) cell.Color(fontHex);
                                    if (isBold) cell.Bold();
                                });
                            }
                        };

                        if (isHeader) table.AddHeaderRow(buildRow);
                        else table.AddRow(buildRow);
                    }

                    page.AddTableWithMetadata(table, mergeMeta);
                }

                foreach (XElement drwEl in wsDoc.Descendants().Where(e => e.Name.LocalName == "drawing"))
                {
                    string? drwRid = Attr(drwEl, "id");
                    if (string.IsNullOrEmpty(drwRid) || !wsRels.TryGetValue(drwRid, out var drwRel) || !xmlDocs.TryGetValue(drwRel.Target, out XDocument? drwDoc))
                        continue;

                    Dictionary<string, (string Type, string Target)> drwRels = OoxmlPdfExporter.LoadPartRels(xmlDocs, drwRel.Target);
                    if (options.IncludeCharts)
                    {
                        foreach (XElement chRef in drwDoc.Descendants().Where(e => e.Name.LocalName == "chart"))
                        {
                            string? cRid = Attr(chRef, "id");
                            if (!string.IsNullOrEmpty(cRid) && drwRels.TryGetValue(cRid, out var cRel) && xmlDocs.TryGetValue(cRel.Target, out XDocument? chDoc))
                                page.AddSpacer(8.0).AddChart(OoxmlPdfExporter.ParseChartSpace(chDoc), 460.0, 220.0);
                        }
                    }

                    if (options.IncludeImages)
                    {
                        foreach (XElement blip in drwDoc.Descendants().Where(e => e.Name.LocalName == "blip"))
                        {
                            string? iRid = Attr(blip, "embed");
                            if (!string.IsNullOrEmpty(iRid) && drwRels.TryGetValue(iRid, out var iRel) && binParts.TryGetValue(iRel.Target, out byte[]? imgBytes))
                                page.AddSpacer(6.0).AddImage(imgBytes, 420.0, 220.0);
                        }
                    }
                }
            });
        }
    }

    private static void AppendWrappedParagraphLines(PdfTableCellBuilder cell, string multiLineText)
    {
        ReadOnlySpan<char> rem = multiLineText.AsSpan();
        bool first = true;
        while (true)
        {
            int idx = rem.IndexOf('\n');
            ReadOnlySpan<char> line = idx >= 0 ? rem[..idx] : rem;
            if (!line.IsEmpty && line[^1] == '\r')
            {
                line = line[..^1];
            }

            string lineStr = line.ToString();
            if (first)
            {
                cell.Text(lineStr);
                first = false;
            }
            else
            {
                cell.AddParagraph(lineStr);
            }

            if (idx < 0)
            {
                break;
            }

            rem = rem[(idx + 1)..];
        }
    }

    private static double[] ComputeColumnWidthPercents(
        XDocument wsDoc,
        Dictionary<(int Row, int Col), CellData> cells,
        List<CellXfStyle> cellXfs,
        int maxCols)
    {
        var widths = new double[maxCols];
        Array.Fill(widths, 8.43);
        Span<bool> hasExplicitWidth = maxCols <= 256 ? stackalloc bool[maxCols] : new bool[maxCols];
        hasExplicitWidth.Clear();
        int explicitCount = 0;

        XElement? colsEl = El(wsDoc.Root, "cols");
        if (colsEl is not null)
        {
            foreach (XElement colEl in Els(colsEl, "col"))
            {
                if (!int.TryParse((string?)colEl.Attribute("min"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int minC)) continue;
                if (!int.TryParse((string?)colEl.Attribute("max"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxC)) maxC = minC;
                if (minC > maxCols || maxC < 1 || maxC < minC) continue;
                if (!double.TryParse((string?)colEl.Attribute("width"), NumberStyles.Float, CultureInfo.InvariantCulture, out double w) || !double.IsFinite(w) || w <= 0.0) continue;

                int lo = Math.Clamp(minC, 1, maxCols);
                int hi = Math.Clamp(maxC, lo, maxCols);
                double clampedW = Math.Clamp(w, 4.0, 64.0);
                for (int c = lo; c <= hi; c++)
                {
                    if (!hasExplicitWidth[c - 1])
                    {
                        hasExplicitWidth[c - 1] = true;
                        explicitCount++;
                    }
                    widths[c - 1] = clampedW;
                }
            }
        }

        if (explicitCount < maxCols)
        {
            int xfCount = cellXfs.Count;
            foreach (KeyValuePair<(int Row, int Col), CellData> kvp in cells)
            {
                int colIdx = kvp.Key.Col - 1;
                if ((uint)colIdx >= (uint)maxCols || hasExplicitWidth[colIdx]) continue;
                string? cellText = kvp.Value.Text;
                if (string.IsNullOrEmpty(cellText)) continue;

                int sIdx = kvp.Value.StyleIndex;
                bool isWrapped = (uint)sIdx < (uint)xfCount && cellXfs[sIdx].WrapText;
                double maxLineLen = 0.0;
                double curLineLen = 0.0;
                for (int ti = 0; ti < cellText.Length; ti++)
                {
                    char ch = cellText[ti];
                    if (ch == '\r') continue;
                    if (ch == '\n' && isWrapped)
                    {
                        if (curLineLen > maxLineLen) maxLineLen = curLineLen;
                        curLineLen = 0.0;
                        continue;
                    }
                    curLineLen += ch >= 0x80 ? 1.8 : 1.0;
                }
                if (curLineLen > maxLineLen) maxLineLen = curLineLen;
                double cap = isWrapped ? 24.0 : 42.0;
                double candidate = Math.Min(cap, maxLineLen + 2.5);
                if (candidate > widths[colIdx]) widths[colIdx] = candidate;
            }
        }

        double sum = 0.0;
        for (int i = 0; i < maxCols; i++) sum += widths[i];
        if (sum <= 0.0)
        {
            Array.Fill(widths, 100.0 / maxCols);
            return widths;
        }

        for (int i = 0; i < maxCols; i++)
            widths[i] = (widths[i] / sum) * 100.0;
        return widths;
    }

    private static PdfPageSize ResolveSheetPageSize(XDocument wsDoc, int maxCols, OoxmlPdfExportOptions options, out bool fitToWidth)
    {
        XElement? pageSetup = Desc(wsDoc.Root, "pageSetup");
        XElement? pageSetUpPr = Desc(wsDoc.Root, "pageSetUpPr");
        string? orientationAttr = (string?)pageSetup?.Attribute("orientation");
        string? paperSizeAttr = (string?)pageSetup?.Attribute("paperSize");
        bool fitToPageAttr = ParseXsdBoolDefaultFalse((string?)pageSetUpPr?.Attribute("fitToPage"));
        bool hasFitToWidth = int.TryParse((string?)pageSetup?.Attribute("fitToWidth"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ftw) && ftw > 0;
        fitToWidth = fitToPageAttr || hasFitToWidth;

        if (options.PageSizeOverride is { } ov) return ov;

        bool landscape = string.Equals(orientationAttr, "landscape", StringComparison.OrdinalIgnoreCase) ||
                         (string.IsNullOrWhiteSpace(orientationAttr) && maxCols > 6);
        bool isLetter = string.Equals(paperSizeAttr, "1", StringComparison.Ordinal);

        return (isLetter, landscape) switch
        {
            (true, true) => PdfPageSize.LetterLandscape,
            (true, false) => PdfPageSize.LetterPortrait,
            (false, true) => PdfPageSize.A4Landscape,
            (false, false) => PdfPageSize.A4Portrait
        };
    }

    private static (List<DxfFormat> Dxfs, List<CellXfStyle> CellXfs, Dictionary<int, string> CustomNumFmts) ParseStyles(Dictionary<string, XDocument> xmlDocs)
    {
        var dxfs = new List<DxfFormat>();
        var xfs = new List<CellXfStyle>();
        var customNumFmts = new Dictionary<int, string>();
        if (!xmlDocs.TryGetValue("xl/styles.xml", out XDocument? stylesDoc) || stylesDoc.Root is null)
            return (dxfs, xfs, customNumFmts);

        foreach (XElement nfEl in Els(El(stylesDoc.Root, "numFmts"), "numFmt"))
        {
            if (int.TryParse((string?)nfEl.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int nfId) &&
                (string?)nfEl.Attribute("formatCode") is { Length: > 0 } code)
            {
                customNumFmts[nfId] = code;
            }
        }

        var fonts = new List<(string? ColorHex, bool Bold)>();
        foreach (XElement fEl in Els(El(stylesDoc.Root, "fonts"), "font"))
        {
            string? clr = NormalizeRgbAttr((string?)El(fEl, "color")?.Attribute("rgb"));
            bool bold = IsSpreadsheetToggleEnabled(El(fEl, "b"));
            fonts.Add((clr, bold));
        }

        var fills = new List<string?>();
        foreach (XElement fillEl in Els(El(stylesDoc.Root, "fills"), "fill"))
        {
            XElement? pat = El(fillEl, "patternFill");
            string? patType = (string?)pat?.Attribute("patternType");
            if (string.Equals(patType, "solid", StringComparison.OrdinalIgnoreCase))
            {
                string? fg = NormalizeRgbAttr((string?)El(pat, "fgColor")?.Attribute("rgb"))
                          ?? NormalizeRgbAttr((string?)El(pat, "bgColor")?.Attribute("rgb"));
                fills.Add(fg);
            }
            else
            {
                fills.Add(null);
            }
        }

        foreach (XElement xfEl in Els(El(stylesDoc.Root, "cellXfs"), "xf"))
        {
            int fontId = int.TryParse((string?)xfEl.Attribute("fontId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fi) ? fi : -1;
            int fillId = int.TryParse((string?)xfEl.Attribute("fillId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fli) ? fli : -1;
            int numFmtId = int.TryParse((string?)xfEl.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int nfi) ? nfi : 0;
            bool applyFill = ParseXsdBoolDefaultTrue((string?)xfEl.Attribute("applyFill"));

            (string? fColor, bool fBold) = fontId >= 0 && fontId < fonts.Count ? fonts[fontId] : (null, false);
            string? fillHex = applyFill && fillId >= 2 && fillId < fills.Count ? fills[fillId] : null;

            XElement? alignEl = El(xfEl, "alignment");
            TextAlignment? hAlign = ((string?)alignEl?.Attribute("horizontal")) switch
            {
                "center" => TextAlignment.Center,
                "right" => TextAlignment.Right,
                "left" => TextAlignment.Left,
                "justify" => TextAlignment.Justify,
                _ => null
            };
            VerticalAlignment? vAlign = ((string?)alignEl?.Attribute("vertical")) switch
            {
                "top" => VerticalAlignment.Top,
                "center" => VerticalAlignment.Middle,
                "bottom" => VerticalAlignment.Bottom,
                _ => null
            };
            bool wrap = ParseXsdBoolDefaultFalse((string?)alignEl?.Attribute("wrapText"));

            xfs.Add(new CellXfStyle(fillHex, fColor, fBold, hAlign, vAlign, wrap, numFmtId));
        }

        foreach (XElement dxf in Els(El(stylesDoc.Root, "dxfs"), "dxf"))
        {
            XElement? patEl = El(El(dxf, "fill"), "patternFill");
            string? fillHex = NormalizeRgbAttr((string?)El(patEl, "bgColor")?.Attribute("rgb") ?? (string?)El(patEl, "fgColor")?.Attribute("rgb"));
            XElement? fontEl = El(dxf, "font");
            string? fontHex = NormalizeRgbAttr((string?)El(fontEl, "color")?.Attribute("rgb"));
            bool bold = IsSpreadsheetToggleEnabled(El(fontEl, "b"));
            dxfs.Add(new DxfFormat(fillHex, fontHex, bold));
        }

        return (dxfs, xfs, customNumFmts);
    }

    private static Dictionary<(int Row, int Col), CellStyleOverride> EvaluateConditionalFormatting(
        XDocument wsDoc,
        Dictionary<(int Row, int Col), CellData> cellMap,
        List<DxfFormat> dxfs,
        int maxRowBound,
        int maxColBound)
    {
        var styles = new Dictionary<(int Row, int Col), CellStyleOverride>();
        if (wsDoc.Root is null || maxRowBound <= 0 || maxColBound <= 0) return styles;

        foreach (XElement cfEl in Els(wsDoc.Root, "conditionalFormatting"))
        {
            string? sqref = (string?)cfEl.Attribute("sqref");
            if (string.IsNullOrWhiteSpace(sqref)) continue;

            List<(int Row, int Col)> targets = ExpandSqref(sqref, maxRowBound, maxColBound);
            if (targets.Count == 0) continue;

            foreach (XElement rule in Els(cfEl, "cfRule"))
            {
                string? type = (string?)rule.Attribute("type");
                if (string.Equals(type, "cellIs", StringComparison.OrdinalIgnoreCase))
                    ApplyCellIsRule(rule, targets, cellMap, dxfs, styles);
                else if (string.Equals(type, "colorScale", StringComparison.OrdinalIgnoreCase))
                    ApplyColorScaleRule(rule, targets, cellMap, styles);
                else if (string.Equals(type, "dataBar", StringComparison.OrdinalIgnoreCase))
                    ApplyDataBarRule(rule, targets, cellMap, styles);
            }
        }

        return styles;
    }

    private static void ApplyCellIsRule(
        XElement rule, List<(int Row, int Col)> targets,
        Dictionary<(int Row, int Col), CellData> cellMap, List<DxfFormat> dxfs,
        Dictionary<(int Row, int Col), CellStyleOverride> styles)
    {
        if (!int.TryParse((string?)rule.Attribute("dxfId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int dxfId) ||
            dxfId < 0 || dxfId >= dxfs.Count)
            return;

        DxfFormat fmt = dxfs[dxfId];
        string op = (string?)rule.Attribute("operator") ?? string.Empty;
        List<string> formulas = Els(rule, "formula").Select(f => f.Value.Trim()).ToList();
        if (formulas.Count == 0) return;

        bool hasNum1 = double.TryParse(formulas[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double f1) && double.IsFinite(f1);
        double f2 = 0.0;
        bool hasNum2 = formulas.Count > 1 && double.TryParse(formulas[1], NumberStyles.Float, CultureInfo.InvariantCulture, out f2) && double.IsFinite(f2);

        foreach ((int r, int c) in targets)
        {
            if (!cellMap.TryGetValue((r, c), out CellData data)) continue;
            bool match = false;
            double? numVal = data.NumericValue is { } existingNum && double.IsFinite(existingNum) ? existingNum : null;
            if (!numVal.HasValue && double.TryParse(data.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed))
                numVal = parsed;
            if (hasNum1 && numVal is { } v)
            {
                match = op switch
                {
                    "greaterThan" => v > f1,
                    "greaterThanOrEqual" => v >= f1,
                    "lessThan" => v < f1,
                    "lessThanOrEqual" => v <= f1,
                    "equal" => Math.Abs(v - f1) < 1e-9,
                    "notEqual" => Math.Abs(v - f1) >= 1e-9,
                    "between" when hasNum2 => v >= Math.Min(f1, f2) && v <= Math.Max(f1, f2),
                    "notBetween" when hasNum2 => v < Math.Min(f1, f2) || v > Math.Max(f1, f2),
                    _ => false
                };
            }
            else if (op is "equal" or "notEqual")
            {
                bool eq = string.Equals(data.Text, formulas[0].Trim('"'), StringComparison.OrdinalIgnoreCase);
                match = op == "equal" ? eq : !eq;
            }

            if (!match) continue;
            CellStyleOverride ov = GetOrAddOverride(styles, r, c);
            if (fmt.FillHex is not null) ov.FillHex = fmt.FillHex;
            if (fmt.FontColorHex is not null) ov.FontColorHex = fmt.FontColorHex;
            if (fmt.Bold) ov.Bold = true;
        }
    }

}
