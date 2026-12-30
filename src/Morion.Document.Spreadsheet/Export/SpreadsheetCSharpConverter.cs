using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Export;

internal static class SpreadsheetCSharpConverter
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private sealed record FontInfo(bool Bold, bool Italic, double? SizePt, string? Name, string? ColorHex);
    private sealed record BorderInfo(bool HasThinBorder, string? ColorHex);
    private sealed record StyleInfo(int FontId, int FillId, int BorderId, int NumFmtId, string? HAlign, string? VAlign, bool WrapText);

    private sealed class WorkbookStyleCatalog
    {
        public Dictionary<int, FontInfo> Fonts { get; } = new();
        public Dictionary<int, string?> Fills { get; } = new();
        public Dictionary<int, BorderInfo> Borders { get; } = new();
        public Dictionary<int, string> NumFmts { get; } = new();
        public List<StyleInfo> CellXfs { get; } = [];
    }

    public static DocumentCSharpExportResult Convert(byte[] rawBytes, TemplatePackage pkg, DocumentCSharpExportOptions options)
    {
        WorkbookReadData wb = WorkbookReader.Read(rawBytes);
        WorkbookStyleCatalog styles = LoadStyles(pkg);

        var assets = new List<DocumentCSharpAsset>();
        var warnings = new List<string>();
        var extraUsings = new SortedSet<string>(StringComparer.Ordinal);
        bool usesFileIo = false;

        int totalRows = 0;
        int totalCells = 0;
        int totalFormulas = 0;
        int totalMerged = 0;
        int totalImages = 0;

        var sb = new StringBuilder(4096);
        sb.AppendLine("var wb = MorionDocument.CreateWorkbook();");
        CSharpCodeFormattingHelper.EmitMetadataChain(
            sb, "wb", options,
            wb.Metadata.Title, wb.Metadata.Author, wb.Metadata.Subject,
            wb.Metadata.Keywords, wb.Metadata.Description, wb.Metadata.Category);

        for (int sIdx = 0; sIdx < wb.Sheets.Count; sIdx++)
        {
            WorksheetReadData sheet = wb.Sheets[sIdx];
            pkg.XmlParts.TryGetValue(TemplatePackage.NormalizePartPath(sheet.PartPath), out XDocument? wsDoc);
            XElement? wsRoot = wsDoc?.Root;
            Dictionary<string, HtmlRelEntry> sheetRels = HtmlExportShared.GetRelationships(pkg, sheet.PartPath);

            sb.AppendLine(CultureInfo.InvariantCulture, $"wb.AddSheet({CSharpCodeFormattingHelper.EscapeString(sheet.Name)}, ws =>");
            sb.AppendLine("{");

            string? tabHex = ExcelStyleLookup.NormalizeOptionalRgbHex((string?)wsRoot?.Element(S + "sheetPr")?.Element(S + "tabColor")?.Attribute("rgb"));
            if (tabHex is not null)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    ws.WithTabColor({CSharpCodeFormattingHelper.EscapeString(tabHex)});");
            }

            EmitFreezeAndAutoFilter(sb, wsRoot);

            foreach (KeyValuePair<int, double> cw in sheet.ColumnWidths.OrderBy(k => k.Key))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    ws.ColumnWidth({CSharpCodeFormattingHelper.FormatInt(cw.Key)}, {CSharpCodeFormattingHelper.FormatDouble(cw.Value)});");
            }

            foreach (KeyValuePair<int, double> rh in sheet.RowHeights.OrderBy(k => k.Key))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    ws.RowHeight({CSharpCodeFormattingHelper.FormatInt(rh.Key)}, {CSharpCodeFormattingHelper.FormatDouble(rh.Value)});");
            }

            foreach (string merged in sheet.MergedRanges)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    ws.MergeCells({CSharpCodeFormattingHelper.EscapeString(merged)});");
                totalMerged++;
            }

            int emittedRowsInSheet = 0;
            foreach (SpreadsheetRowData row in sheet.Rows)
            {
                if (options.MaxSpreadsheetRowsPerSheet.HasValue && emittedRowsInSheet >= options.MaxSpreadsheetRowsPerSheet.Value)
                {
                    warnings.Add($"Worksheet '{sheet.Name}' truncated at {options.MaxSpreadsheetRowsPerSheet.Value} rows.");
                    break;
                }

                emittedRowsInSheet++;
                totalRows++;

                foreach (SpreadsheetCellData cell in row.Cells)
                {
                    if (cell.IsEmpty && !cell.HasFormula && !cell.StyleIndex.HasValue) continue;
                    EmitCell(sb, cell, styles, extraUsings, ref totalCells, ref totalFormulas);
                }
            }

            EmitWorksheetImages(sb, pkg, wsRoot, sheetRels, options, assets, warnings, ref usesFileIo, ref totalImages);
            sb.AppendLine("});");
        }

        string code = CSharpCodeFormattingHelper.WrapDocumentCode(
            options,
            DocumentCSharpSourceKind.Spreadsheet,
            extraUsings,
            usesFileIo,
            sb.ToString(),
            "wb",
            "generated_workbook.xlsx");

        var stats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sheets"] = CSharpCodeFormattingHelper.FormatInt(wb.Sheets.Count),
            ["rows"] = CSharpCodeFormattingHelper.FormatInt(totalRows),
            ["cells"] = CSharpCodeFormattingHelper.FormatInt(totalCells),
            ["formulas"] = CSharpCodeFormattingHelper.FormatInt(totalFormulas),
            ["mergedRanges"] = CSharpCodeFormattingHelper.FormatInt(totalMerged),
            ["images"] = CSharpCodeFormattingHelper.FormatInt(totalImages)
        };

        return new DocumentCSharpExportResult(
            code,
            DocumentCSharpSourceKind.Spreadsheet,
            options.CodeStyle,
            options.ImageMode,
            assets,
            stats,
            warnings);
    }

    private static void EmitFreezeAndAutoFilter(StringBuilder sb, XElement? wsRoot)
    {
        if (wsRoot is null) return;

        XElement? pane = wsRoot.Element(S + "sheetViews")?.Element(S + "sheetView")?.Element(S + "pane");
        if (pane is not null)
        {
            string? state = (string?)pane.Attribute("state");
            if (string.Equals(state, "frozen", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(state, "frozenSplit", StringComparison.OrdinalIgnoreCase))
            {
                int ySplit = int.TryParse((string?)pane.Attribute("ySplit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int y) ? y : 0;
                int xSplit = int.TryParse((string?)pane.Attribute("xSplit"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ? x : 0;
                if (ySplit > 0 || xSplit > 0)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    ws.FreezePanes({CSharpCodeFormattingHelper.FormatInt(ySplit)}, {CSharpCodeFormattingHelper.FormatInt(xSplit)});");
                }
            }
        }

        string? autoFilterRef = (string?)wsRoot.Element(S + "autoFilter")?.Attribute("ref");
        if (!string.IsNullOrWhiteSpace(autoFilterRef))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"    ws.AutoFilter({CSharpCodeFormattingHelper.EscapeString(autoFilterRef.Trim())});");
        }
    }

    private static void EmitCell(
        StringBuilder sb,
        SpreadsheetCellData cell,
        WorkbookStyleCatalog styles,
        SortedSet<string> extraUsings,
        ref int totalCells,
        ref int totalFormulas)
    {
        var calls = new List<string>();
        bool emittedValue = false;

        if (cell.HasFormula && !string.IsNullOrWhiteSpace(cell.Formula?.Trim().TrimStart('=')))
        {
            calls.Add($".Formula({CSharpCodeFormattingHelper.EscapeString(cell.Formula!.Trim())})");
            totalFormulas++;
            emittedValue = true;
        }
        else
        {
            switch (cell.ValueType)
            {
                case SpreadsheetReadValueType.Text:
                case SpreadsheetReadValueType.Error:
                    calls.Add($".Text({CSharpCodeFormattingHelper.EscapeString(cell.RawValue ?? string.Empty)})");
                    emittedValue = true;
                    break;
                case SpreadsheetReadValueType.Boolean when cell.TryGetBoolean(out bool bVal):
                    calls.Add($".Boolean({(bVal ? "true" : "false")})");
                    emittedValue = true;
                    break;
                case SpreadsheetReadValueType.Date when cell.TryGetDateTime(out DateTime dt):
                    calls.Add(string.Create(CultureInfo.InvariantCulture,
                        $".Date(new DateTime({dt.Year}, {dt.Month}, {dt.Day}, {dt.Hour}, {dt.Minute}, {dt.Second}, DateTimeKind.Unspecified))"));
                    emittedValue = true;
                    break;
                case SpreadsheetReadValueType.Number when cell.TryGetDouble(out double dVal):
                    if (!double.IsFinite(dVal))
                    {
                        string specialDouble = double.IsNaN(dVal)
                            ? "double.NaN"
                            : (dVal > 0 ? "double.PositiveInfinity" : "double.NegativeInfinity");
                        calls.Add($".Number({specialDouble})");
                    }
                    else if (Math.Abs(dVal) <= 9_007_199_254_740_991.0 && Math.Truncate(dVal) == dVal)
                    {
                        calls.Add(string.Create(CultureInfo.InvariantCulture, $".Integer({(long)dVal}L)"));
                    }
                    else
                    {
                        calls.Add($".Number({dVal.ToString("G17", CultureInfo.InvariantCulture)})");
                    }
                    emittedValue = true;
                    break;
            }
        }

        if (!string.IsNullOrEmpty(cell.NumberFormatCode) &&
            !string.Equals(cell.NumberFormatCode, "General", StringComparison.OrdinalIgnoreCase))
        {
            calls.Add($".NumberFormat({CSharpCodeFormattingHelper.EscapeString(cell.NumberFormatCode)})");
        }

        if (cell.StyleIndex.HasValue && cell.StyleIndex.Value >= 0 && cell.StyleIndex.Value < styles.CellXfs.Count)
        {
            StyleInfo xf = styles.CellXfs[cell.StyleIndex.Value];
            if (styles.Fonts.TryGetValue(xf.FontId, out FontInfo? font))
            {
                if (font.Bold) calls.Add(".Bold()");
                if (font.Italic) calls.Add(".Italic()");
                if (font.SizePt.HasValue && Math.Abs(font.SizePt.Value - 11.0) > 0.1)
                {
                    calls.Add($".FontSize({CSharpCodeFormattingHelper.FormatDouble(font.SizePt.Value, 1)})");
                }
                if (!string.IsNullOrWhiteSpace(font.ColorHex))
                {
                    calls.Add($".FontColor({CSharpCodeFormattingHelper.EscapeString(font.ColorHex)})");
                }
            }

            if (styles.Fills.TryGetValue(xf.FillId, out string? fillHex) && !string.IsNullOrWhiteSpace(fillHex))
            {
                calls.Add($".Fill({CSharpCodeFormattingHelper.EscapeString(fillHex)})");
            }

            if (xf.HAlign is not null)
            {
                calls.Add($".Align(TextAlignment.{xf.HAlign})");
            }

            if (xf.VAlign is not null)
            {
                calls.Add($".VAlign(VerticalAlignment.{xf.VAlign})");
            }

            if (xf.WrapText)
            {
                calls.Add(".WrapText()");
            }

            if (styles.Borders.TryGetValue(xf.BorderId, out BorderInfo? border) && border.HasThinBorder)
            {
                extraUsings.Add("Morion.Document.Spreadsheet");
                string colorArg = border.ColorHex is not null ? $", {CSharpCodeFormattingHelper.EscapeString(border.ColorHex)}" : string.Empty;
                calls.Add($".Border(SpreadsheetBorderStyle.Thin{colorArg})");
            }
        }

        if (!emittedValue && calls.Count == 0)
        {
            return;
        }

        totalCells++;
        sb.AppendLine(CultureInfo.InvariantCulture, $"    ws.Cell({CSharpCodeFormattingHelper.EscapeString(cell.Address)}, c => c{string.Concat(calls)});");
    }

    private static void EmitWorksheetImages(
        StringBuilder sb,
        TemplatePackage pkg,
        XElement? wsRoot,
        Dictionary<string, HtmlRelEntry> sheetRels,
        DocumentCSharpExportOptions options,
        List<DocumentCSharpAsset> assets,
        List<string> warnings,
        ref bool usesFileIo,
        ref int totalImages)
    {
        if (wsRoot is null) return;
        string? drawingRid = (string?)wsRoot.Element(S + "drawing")?.Attribute(R + "id");
        if (string.IsNullOrEmpty(drawingRid) || !sheetRels.TryGetValue(drawingRid, out HtmlRelEntry drawRel)) return;

        string drawPart = TemplatePackage.NormalizePartPath(drawRel.Target);
        if (!pkg.XmlParts.TryGetValue(drawPart, out XDocument? drawDoc) || drawDoc.Root is null) return;

        Dictionary<string, HtmlRelEntry> drawRels = HtmlExportShared.GetRelationships(pkg, drawPart);
        foreach (XElement anchor in drawDoc.Root.Elements())
        {
            if (anchor.Name != Xdr + "twoCellAnchor" && anchor.Name != Xdr + "oneCellAnchor") continue;
            XElement? pic = anchor.Element(Xdr + "pic");
            string? imgRid = (string?)pic?.Element(Xdr + "blipFill")?.Element(A + "blip")?.Attribute(R + "embed");
            if (string.IsNullOrEmpty(imgRid) || !drawRels.TryGetValue(imgRid, out HtmlRelEntry imgRel)) continue;

            string imgPart = TemplatePackage.NormalizePartPath(imgRel.Target);
            if (!pkg.BinaryParts.TryGetValue(imgPart, out byte[]? imgBytes) || imgBytes.Length == 0) continue;

            XElement? from = anchor.Element(Xdr + "from");
            int col1 = int.TryParse((string?)from?.Element(Xdr + "col"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int c0) ? c0 + 1 : 1;
            int row1 = int.TryParse((string?)from?.Element(Xdr + "row"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r0) ? r0 + 1 : 1;

            totalImages++;
            bool registered = CSharpCodeFormattingHelper.RegisterImageAsset(
                assets, imgBytes, options, out string? expr, out string? comment, out bool fileIo, warnings);
            if (fileIo) usesFileIo = true;

            if (!registered)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"    {comment}");
                continue;
            }

            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"    ws.AddImage({expr}, {col1}, {row1});"));
        }
    }

    private static WorkbookStyleCatalog LoadStyles(TemplatePackage pkg)
    {
        var catalog = new WorkbookStyleCatalog();
        if (!pkg.XmlParts.TryGetValue("xl/styles.xml", out XDocument? stylesDoc) || stylesDoc.Root is null)
        {
            return catalog;
        }

        XElement root = stylesDoc.Root;
        int fontIdx = 0;
        foreach (XElement f in root.Element(S + "fonts")?.Elements(S + "font") ?? Enumerable.Empty<XElement>())
        {
            bool bold = IsXmlToggleTrue(f.Element(S + "b"));
            bool italic = IsXmlToggleTrue(f.Element(S + "i"));
            double? sz = double.TryParse((string?)f.Element(S + "sz")?.Attribute("val"), NumberStyles.Float, CultureInfo.InvariantCulture, out double s) ? s : null;
            string? name = (string?)f.Element(S + "name")?.Attribute("val");
            string? colorHex = ExcelStyleLookup.NormalizeOptionalRgbHex((string?)f.Element(S + "color")?.Attribute("rgb"));
            catalog.Fonts[fontIdx++] = new FontInfo(bold, italic, sz, name, colorHex);
        }

        int fillIdx = 0;
        foreach (XElement fl in root.Element(S + "fills")?.Elements(S + "fill") ?? Enumerable.Empty<XElement>())
        {
            XElement? pat = fl.Element(S + "patternFill");
            string? patType = (string?)pat?.Attribute("patternType");
            string? fillHex = string.Equals(patType, "solid", StringComparison.OrdinalIgnoreCase)
                ? ExcelStyleLookup.NormalizeOptionalRgbHex((string?)pat?.Element(S + "fgColor")?.Attribute("rgb"))
                : null;
            catalog.Fills[fillIdx++] = fillHex;
        }

        int borderIdx = 0;
        foreach (XElement b in root.Element(S + "borders")?.Elements(S + "border") ?? Enumerable.Empty<XElement>())
        {
            bool hasEdge = !string.IsNullOrEmpty((string?)b.Element(S + "top")?.Attribute("style")) ||
                           !string.IsNullOrEmpty((string?)b.Element(S + "bottom")?.Attribute("style")) ||
                           !string.IsNullOrEmpty((string?)b.Element(S + "left")?.Attribute("style")) ||
                           !string.IsNullOrEmpty((string?)b.Element(S + "right")?.Attribute("style"));
            string? borderColor = ExcelStyleLookup.NormalizeOptionalRgbHex(
                (string?)b.Element(S + "top")?.Element(S + "color")?.Attribute("rgb") ??
                (string?)b.Element(S + "left")?.Element(S + "color")?.Attribute("rgb"));
            catalog.Borders[borderIdx++] = new BorderInfo(hasEdge, borderColor);
        }

        foreach (XElement xf in root.Element(S + "cellXfs")?.Elements(S + "xf") ?? Enumerable.Empty<XElement>())
        {
            int fId = int.TryParse((string?)xf.Attribute("fontId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fi) ? fi : 0;
            int flId = int.TryParse((string?)xf.Attribute("fillId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fli) ? fli : 0;
            int brId = int.TryParse((string?)xf.Attribute("borderId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bri) ? bri : 0;
            int nfId = int.TryParse((string?)xf.Attribute("numFmtId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int nfi) ? nfi : 0;

            XElement? alignEl = xf.Element(S + "alignment");
            string? hAlign = (string?)alignEl?.Attribute("horizontal") switch
            {
                "center" => nameof(TextAlignment.Center),
                "right" => nameof(TextAlignment.Right),
                "justify" => nameof(TextAlignment.Justify),
                "left" => nameof(TextAlignment.Left),
                _ => null
            };
            string? vAlign = (string?)alignEl?.Attribute("vertical") switch
            {
                "center" => nameof(VerticalAlignment.Middle),
                "bottom" => nameof(VerticalAlignment.Bottom),
                "top" => nameof(VerticalAlignment.Top),
                _ => null
            };
            bool wrap = string.Equals((string?)alignEl?.Attribute("wrapText"), "1", StringComparison.Ordinal) ||
                        string.Equals((string?)alignEl?.Attribute("wrapText"), "true", StringComparison.OrdinalIgnoreCase);

            catalog.CellXfs.Add(new StyleInfo(fId, flId, brId, nfId, hAlign, vAlign, wrap));
        }

        return catalog;
    }

    private static bool IsXmlToggleTrue(XElement? el)
    {
        if (el is null) return false;
        string? val = (string?)el.Attribute("val");
        return val is null || (!string.Equals(val, "0", StringComparison.Ordinal) &&
                               !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase));
    }
}
