using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Spreadsheet;
using Morion.Document.Markdown.Core.Rendering;

namespace Morion.Document.Markdown.Reverse;

/// <summary>將 Excel (<c>.xlsx</c> / <c>.xltx</c> / Flat OPC <c>.xml</c>) 工作表、動態陣列外溢儲存格、公式計算結果、日期／布林值、超連結與內嵌圖片轉換為 GFM 管線表格 Markdown。</summary>
internal static class WorkbookToMarkdownConverter
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static DocumentToMarkdownResult Convert(byte[] bytes, DocumentToMarkdownOptions options)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var warnings = new List<string>();
        Dictionary<string, byte[]> rawParts = WordToMarkdownConverter.LoadParts(bytes, out Dictionary<string, XDocument> xmlParts, warnings);
        WordToMarkdownConverter.EnsureNoMacros(rawParts, xmlParts);

        byte[] opcBytes = FlatOpcXmlConverter.IsFlatOpcXml(bytes)
            ? FlatOpcXmlConverter.FromFlatOpcXml(bytes)
            : bytes;
        WorkbookReadData wb = MorionDocument.ReadWorkbook(opcBytes);
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> evaluated =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(wb);

        var assets = new List<MarkdownDocumentAsset>();
        var sb = new StringBuilder(2048);

        if (options.IncludeYamlFrontMatter &&
            (!string.IsNullOrWhiteSpace(wb.Metadata.Title) ||
             !string.IsNullOrWhiteSpace(wb.Metadata.Author) ||
             !string.IsNullOrWhiteSpace(wb.Metadata.Subject)))
        {
            sb.AppendLine("---");
            if (!string.IsNullOrWhiteSpace(wb.Metadata.Title)) sb.Append("title: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(wb.Metadata.Title!));
            if (!string.IsNullOrWhiteSpace(wb.Metadata.Author)) sb.Append("author: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(wb.Metadata.Author!));
            if (!string.IsNullOrWhiteSpace(wb.Metadata.Subject)) sb.Append("subject: ").AppendLine(Workspace.MarkdownOutlineAndStatsHelper.FormatYamlScalar(wb.Metadata.Subject!));
            sb.AppendLine("---").AppendLine();
        }

        int totalRowsEmitted = 0;
        foreach (WorksheetReadData sheet in wb.Sheets)
        {
            sb.Append("## ").AppendLine(sheet.Name).AppendLine();

            Dictionary<string, string> sheetHyperlinks = ReadSheetHyperlinks(xmlParts, sheet.PartPath);

            int minRow = int.MaxValue;
            int maxRow = 0;
            int minCol = int.MaxValue;
            int maxCol = 0;
            var cellValues = new Dictionary<(int Row, int Col), string>();
            var cellAlignments = new List<(int Row, int Col, string Align)>();

            for (int r = 0; r < sheet.Rows.Count; r++)
            {
                SpreadsheetRowData rowData = sheet.Rows[r];
                for (int c = 0; c < rowData.Cells.Count; c++)
                {
                    SpreadsheetCellData cell = rowData.Cells[c];
                    string val = FormatCellValue(sheet.Name, cell, evaluated, warnings);
                    if (!string.IsNullOrEmpty(val))
                    {
                        RecordCellDisplay(cell.Row1Based, cell.Column1Based, cell.Address, val, sheetHyperlinks, cellValues,
                            ref minRow, ref maxRow, ref minCol, ref maxCol);

                        if (!string.IsNullOrEmpty(cell.HorizontalAlignment))
                        {
                            cellAlignments.Add((cell.Row1Based, cell.Column1Based, cell.HorizontalAlignment));
                        }
                    }
                }
            }

            // Merge dynamic-array spilled cells from evaluated formulas that have no explicit <c> element in sheet.Rows.
            foreach (KeyValuePair<(string SheetName, int Row1Based, int Column1Based), FormulaValue> kvp in evaluated)
            {
                if (!string.Equals(kvp.Key.SheetName, sheet.Name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int row1Based = kvp.Key.Row1Based;
                int col1Based = kvp.Key.Column1Based;
                if (row1Based < 1 || col1Based < 1 || cellValues.ContainsKey((row1Based, col1Based)))
                {
                    continue;
                }

                string val = SpreadsheetFormulaEvaluator.FormatFormulaDisplayValue(kvp.Value);
                if (kvp.Value.Kind == FormulaValueKind.Error)
                {
                    warnings.Add(string.Create(CultureInfo.InvariantCulture,
                        $"Sheet '{sheet.Name}' R{row1Based}C{col1Based} evaluated to error '{val}'."));
                }

                if (!string.IsNullOrEmpty(val))
                {
                    string addr = FormatCellAddress(row1Based, col1Based);
                    RecordCellDisplay(row1Based, col1Based, addr, val, sheetHyperlinks, cellValues,
                        ref minRow, ref maxRow, ref minCol, ref maxCol);
                }
            }

            var colAlignments = new Dictionary<int, string>();
            for (int i = 0; i < cellAlignments.Count; i++)
            {
                (int row1Based, int col1Based, string align) = cellAlignments[i];
                if (row1Based > minRow && !colAlignments.ContainsKey(col1Based))
                {
                    colAlignments[col1Based] = align;
                }
            }

            List<string> sheetImageTokens = ExtractSheetImages(sheet.PartPath, rawParts, xmlParts, options, assets, warnings, sheet.Name);

            bool hasCells = maxRow > 0 && maxCol > 0 && minRow != int.MaxValue && minCol != int.MaxValue;
            if (!hasCells && sheetImageTokens.Count == 0)
            {
                sb.AppendLine("*Empty sheet*").AppendLine();
                continue;
            }

            if (hasCells)
            {
                int startCol = minCol > 1 ? minCol : 1;
                int headerRow = minRow;

                sb.Append('|');
                for (int c = startCol; c <= maxCol; c++)
                {
                    sb.Append(' ').Append(cellValues.GetValueOrDefault((headerRow, c), string.Empty)).Append(" |");
                }
                sb.AppendLine();

                sb.Append('|');
                for (int c = startCol; c <= maxCol; c++)
                {
                    string sep = colAlignments.GetValueOrDefault(c) switch
                    {
                        string a when string.Equals(a, "center", StringComparison.OrdinalIgnoreCase) => " :---: |",
                        string a when string.Equals(a, "right", StringComparison.OrdinalIgnoreCase) => " ---: |",
                        string a when string.Equals(a, "left", StringComparison.OrdinalIgnoreCase) => " :--- |",
                        _ => " --- |"
                    };
                    sb.Append(sep);
                }
                sb.AppendLine();

                int sheetRowsEmitted = 1; // headerRow counts as row 1 of emitted table rows
                bool truncated = false;
                for (int r = headerRow + 1; r <= maxRow; r++)
                {
                    if (sheetRowsEmitted >= options.MaxSpreadsheetRowsPerSheet)
                    {
                        truncated = true;
                        break;
                    }

                    sb.Append('|');
                    for (int c = startCol; c <= maxCol; c++)
                    {
                        sb.Append(' ').Append(cellValues.GetValueOrDefault((r, c), string.Empty)).Append(" |");
                    }
                    sb.AppendLine();
                    sheetRowsEmitted++;
                    totalRowsEmitted++;
                }

                if (truncated)
                {
                    warnings.Add(string.Create(CultureInfo.InvariantCulture,
                        $"Sheet '{sheet.Name}' truncated to {options.MaxSpreadsheetRowsPerSheet} rows."));
                }

                sb.AppendLine();
            }

            foreach (string imgToken in sheetImageTokens)
            {
                sb.AppendLine(imgToken).AppendLine();
            }
        }

        var stats = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sheets"] = wb.Sheets.Count.ToString(CultureInfo.InvariantCulture),
            ["rows"] = totalRowsEmitted.ToString(CultureInfo.InvariantCulture),
            ["images"] = assets.Count.ToString(CultureInfo.InvariantCulture)
        };

        return new DocumentToMarkdownResult(sb.ToString().TrimEnd() + "\n", MarkdownSourceDocumentKind.Spreadsheet, assets, stats, warnings);
    }

    private static void RecordCellDisplay(
        int row1Based,
        int col1Based,
        string address,
        string rawDisplay,
        Dictionary<string, string> sheetHyperlinks,
        Dictionary<(int Row, int Col), string> cellValues,
        ref int minRow,
        ref int maxRow,
        ref int minCol,
        ref int maxCol)
    {
        string escaped = rawDisplay.Replace("|", "\\|", StringComparison.Ordinal)
                                   .Replace("\r\n", " ", StringComparison.Ordinal)
                                   .Replace("\r", " ", StringComparison.Ordinal)
                                   .Replace("\n", " ", StringComparison.Ordinal);

        if (sheetHyperlinks.TryGetValue(address, out string? linkUrl))
        {
            string safeDest = WordToMarkdownConverter.FormatMarkdownLinkDestination(linkUrl)
                .Replace("|", "%7C", StringComparison.Ordinal);
            escaped = $"[{escaped}]({safeDest})";
        }

        cellValues[(row1Based, col1Based)] = escaped;
        if (row1Based < minRow) minRow = row1Based;
        if (row1Based > maxRow) maxRow = row1Based;
        if (col1Based < minCol) minCol = col1Based;
        if (col1Based > maxCol) maxCol = col1Based;
    }

    private static string FormatCellAddress(int row1Based, int col1Based)
    {
        Span<char> colChars = stackalloc char[8];
        int idx = colChars.Length;
        int col = col1Based;
        while (col > 0)
        {
            col--;
            colChars[--idx] = (char)('A' + (col % 26));
            col /= 26;
        }

        ReadOnlySpan<char> prefix = colChars[idx..];
        return string.Create(CultureInfo.InvariantCulture, $"{prefix}{row1Based}");
    }

    private static string FormatCellValue(
        string sheetName,
        SpreadsheetCellData cell,
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> evaluated,
        List<string> warnings)
    {
        if (evaluated.TryGetValue((sheetName, cell.Row1Based, cell.Column1Based), out FormulaValue fv))
        {
            string formatted = SpreadsheetFormulaEvaluator.FormatFormulaDisplayValue(fv);
            if (fv.Kind == FormulaValueKind.Error)
            {
                warnings.Add(string.Create(CultureInfo.InvariantCulture,
                    $"Sheet '{sheetName}' R{cell.Row1Based}C{cell.Column1Based} evaluated to error '{formatted}'."));
            }
            return formatted;
        }

        if (cell.ValueType == SpreadsheetReadValueType.Date && cell.TryGetDateTime(out DateTime dt))
        {
            return dt.TimeOfDay == TimeSpan.Zero
                ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        if (cell.ValueType == SpreadsheetReadValueType.Boolean && cell.TryGetBoolean(out bool bv))
        {
            return bv ? "TRUE" : "FALSE";
        }

        return cell.RawValue ?? string.Empty;
    }

    private static Dictionary<string, string> ReadSheetHyperlinks(Dictionary<string, XDocument> xmlParts, string sheetPartPath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(sheetPartPath) ||
            !xmlParts.TryGetValue(sheetPartPath, out XDocument? sheetDoc) ||
            sheetDoc.Root is null)
        {
            return map;
        }

        XElement? hyperlinksEl = sheetDoc.Root.Element(S + "hyperlinks");
        if (hyperlinksEl is null)
        {
            return map;
        }

        Dictionary<string, (string Type, string Target)> rels = WordToMarkdownConverter.ReadRelationships(xmlParts, sheetPartPath);
        foreach (XElement hl in hyperlinksEl.Elements(S + "hyperlink"))
        {
            string? cellRef = (string?)hl.Attribute("ref");
            if (string.IsNullOrEmpty(cellRef)) continue;

            string? rid = (string?)hl.Attribute(R + "id");
            string? location = (string?)hl.Attribute("location");
            string? targetUrl = null;
            if (!string.IsNullOrEmpty(rid) && rels.TryGetValue(rid, out (string Type, string Target) rel))
            {
                targetUrl = !string.IsNullOrEmpty(location) ? $"{rel.Target}#{location}" : rel.Target;
            }
            else if (!string.IsNullOrEmpty(location))
            {
                targetUrl = $"#{location}";
            }

            if (!string.IsNullOrWhiteSpace(targetUrl) && !MarkdownHtmlRenderer.IsDangerousUrl(targetUrl))
            {
                int colonIdx = cellRef.IndexOf(':');
                string anchorCell = colonIdx > 0 ? cellRef[..colonIdx] : cellRef;
                map[anchorCell] = targetUrl;
            }
        }

        return map;
    }

    private static List<string> ExtractSheetImages(
        string sheetPartPath,
        Dictionary<string, byte[]> rawParts,
        Dictionary<string, XDocument> xmlParts,
        DocumentToMarkdownOptions options,
        List<MarkdownDocumentAsset> assets,
        List<string> warnings,
        string sheetName)
    {
        var tokens = new List<string>();
        if (string.IsNullOrEmpty(sheetPartPath) ||
            !xmlParts.TryGetValue(sheetPartPath, out XDocument? sheetDoc) ||
            sheetDoc.Root is null)
        {
            return tokens;
        }

        Dictionary<string, (string Type, string Target)> sheetRels = WordToMarkdownConverter.ReadRelationships(xmlParts, sheetPartPath);
        foreach (XElement drawingRef in sheetDoc.Root.Elements(S + "drawing"))
        {
            string? drawingRid = (string?)drawingRef.Attribute(R + "id");
            if (string.IsNullOrEmpty(drawingRid) ||
                !sheetRels.TryGetValue(drawingRid, out (string Type, string Target) drawingRel) ||
                !xmlParts.TryGetValue(drawingRel.Target, out XDocument? drawingDoc) ||
                drawingDoc.Root is null)
            {
                continue;
            }

            Dictionary<string, (string Type, string Target)> drawingRels = WordToMarkdownConverter.ReadRelationships(xmlParts, drawingRel.Target);
            foreach (XElement pic in drawingDoc.Root.Descendants(Xdr + "pic"))
            {
                string? blipRid = WordToMarkdownConverter.ResolveBlipRelId(pic.Element(Xdr + "blipFill")?.Element(A + "blip"));
                if (string.IsNullOrEmpty(blipRid)) continue;

                if (drawingRels.TryGetValue(blipRid, out (string Type, string Target) imgRel) &&
                    rawParts.TryGetValue(imgRel.Target, out byte[]? imgBytes))
                {
                    string? alt = (string?)pic.Element(Xdr + "nvPicPr")?.Element(Xdr + "cNvPr")?.Attribute("descr");
                    var imgSb = new StringBuilder();
                    WordToMarkdownConverter.EmitImageToken(imgBytes, Path.GetExtension(imgRel.Target), options, assets, imgSb, alt);
                    if (imgSb.Length > 0)
                    {
                        tokens.Add(imgSb.ToString());
                    }
                }
                else
                {
                    warnings.Add($"Sheet '{sheetName}': unresolved image relationship '{blipRid}'.");
                }
            }
        }

        return tokens;
    }
}
