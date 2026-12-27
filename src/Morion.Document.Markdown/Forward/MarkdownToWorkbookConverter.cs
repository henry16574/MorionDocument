using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Spreadsheet;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Syntax;

namespace Morion.Document.Markdown.Forward;

/// <summary>將 Markdown GFM 表格或文件結構轉換為 Excel (<c>.xlsx</c>) 活頁簿。</summary>
internal static class MarkdownToWorkbookConverter
{
    public static byte[] Convert(string markdown, MarkdownToWorkbookOptions? options = null)
    {
        options ??= MarkdownToWorkbookOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        MarkdownDocument ast = MorionMarkdown.Parse(markdown ?? string.Empty, MarkdownParseOptions.Default);
        WorkbookBuilder wb = MorionDocument.CreateWorkbook();

        Dictionary<string, string> yaml = MarkdownOutlineAndStatsHelper.ParseYamlKeyValues(ast.YamlFrontMatter);
        wb.WithMetadata(m =>
        {
            if (yaml.TryGetValue("title", out string? t)) m.Title(t);
            if (yaml.TryGetValue("author", out string? a)) m.Author(a);
        });

        List<(string SheetName, MarkdownTableBlock Table)> tables = CollectNamedTables(ast.Blocks);
        var usedSheetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (tables.Count > 0)
        {
            foreach ((string candidateName, MarkdownTableBlock table) in tables)
            {
                string sheetName = MakeUniqueSheetName(candidateName, usedSheetNames);
                wb.AddSheet(sheetName, ws => PopulateTableWorksheet(ws, table));
            }
        }
        else if (options.CreateSummarySheetWhenNoTables)
        {
            wb.AddSheet("Document", ws =>
            {
                ws.FreezeTopRow();
                ws.Cell("A1", c => c.Text("Line").Bold().Fill("#EFF6FF"))
                  .Cell("B1", c => c.Text("Type").Bold().Fill("#EFF6FF"))
                  .Cell("C1", c => c.Text("Content").Bold().Fill("#EFF6FF"));
                ws.ColumnWidth(1, 10).ColumnWidth(2, 18).ColumnWidth(3, 64);

                int row = 2;
                for (int i = 0; i < ast.Blocks.Count; i++)
                {
                    MarkdownBlock block = ast.Blocks[i];
                    string text = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText([block]);
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    string blockType = GetSemanticBlockKindName(block);
                    ws.Cell(row, 1, c => c.Integer(block.LineNumber))
                      .Cell(row, 2, c => c.Text(blockType))
                      .Cell(row, 3, c => c.Text(text));
                    row++;
                }

                foreach (KeyValuePair<string, MarkdownFootnoteDefinition> pair in ast.FootnoteDefinitions)
                {
                    string fnText = MarkdownOutlineAndStatsHelper.FlattenBlocksToPlainText(pair.Value.Blocks);
                    if (string.IsNullOrWhiteSpace(fnText)) continue;
                    ws.Cell(row, 1, c => c.Integer(pair.Value.LineNumber))
                      .Cell(row, 2, c => c.Text("Footnote"))
                      .Cell(row, 3, c => c.Text($"[^{pair.Key}]: {fnText}"));
                    row++;
                }
            });
        }
        else
        {
            wb.AddSheet("Sheet1", ws => ws.Cell("A1", c => c.Text(string.Empty)));
        }

        return wb.ToBytes();
    }

    private static string GetSemanticBlockKindName(MarkdownBlock block) => block switch
    {
        MarkdownHeadingBlock => "Heading",
        MarkdownParagraphBlock => "Paragraph",
        MarkdownFencedCodeBlock => "FencedCode",
        MarkdownIndentedCodeBlock => "IndentedCode",
        MarkdownDiagramBlock => "MermaidDiagram",
        MarkdownMathBlock => "Math",
        MarkdownQuoteBlock => "Quote",
        MarkdownAlertBlock => "Alert",
        MarkdownListBlock => "List",
        MarkdownTableBlock => "Table",
        MarkdownDefinitionListBlock => "DefinitionList",
        MarkdownThematicBreakBlock => "ThematicBreak",
        MarkdownHtmlBlock => "Html",
        _ => "Block"
    };

    private static List<(string SheetName, MarkdownTableBlock Table)> CollectNamedTables(IReadOnlyList<MarkdownBlock> blocks)
    {
        var result = new List<(string SheetName, MarkdownTableBlock Table)>();
        string lastHeading = "Table";
        int index = 1;
        CollectNamedTablesCore(blocks, result, ref lastHeading, ref index);
        return result;
    }

    private static void CollectNamedTablesCore(
        IReadOnlyList<MarkdownBlock> blocks,
        List<(string SheetName, MarkdownTableBlock Table)> result,
        ref string lastHeading,
        ref int index)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case MarkdownHeadingBlock h:
                    string hText = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(h.Inlines).Trim();
                    if (!string.IsNullOrEmpty(hText))
                    {
                        lastHeading = hText;
                    }
                    break;

                case MarkdownTableBlock table:
                    string baseName = lastHeading == "Table" ? $"Table{index}" : lastHeading;
                    result.Add((baseName, table));
                    index++;
                    break;

                case MarkdownQuoteBlock quote:
                    CollectNamedTablesCore(quote.Blocks, result, ref lastHeading, ref index);
                    break;

                case MarkdownAlertBlock alert:
                    CollectNamedTablesCore(alert.Blocks, result, ref lastHeading, ref index);
                    break;

                case MarkdownListBlock list:
                    for (int j = 0; j < list.Items.Count; j++)
                    {
                        CollectNamedTablesCore(list.Items[j].Blocks, result, ref lastHeading, ref index);
                    }
                    break;

                case MarkdownDefinitionListBlock defList:
                    for (int j = 0; j < defList.Items.Count; j++)
                    {
                        foreach (IReadOnlyList<MarkdownBlock> def in defList.Items[j].Definitions)
                        {
                            CollectNamedTablesCore(def, result, ref lastHeading, ref index);
                        }
                    }
                    break;
            }
        }
    }

    private static void PopulateTableWorksheet(WorksheetBuilder ws, MarkdownTableBlock table)
    {
        if (table.Headers.Count == 0)
        {
            ws.Cell("A1", c => c.Text(string.Empty));
            return;
        }

        ws.FreezeTopRow();
        for (int c = 0; c < table.Headers.Count; c++)
        {
            int col1 = c + 1;
            string header = MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(table.Headers[c].Inlines).Trim();
            TextAlignment? colAlign = ResolveColumnAlignment(table.Alignments, c);
            ws.Cell(1, col1, cell =>
            {
                cell.Text(header).Bold().Fill("#EFF6FF").FontColor("#0F172A");
                if (colAlign.HasValue) cell.Align(colAlign.Value);
            });
            ws.ColumnWidth(col1, Math.Clamp(header.Length + 8, 14, 42));
        }

        for (int r = 0; r < table.Rows.Count; r++)
        {
            int row1 = r + 2;
            IReadOnlyList<MarkdownTableCell> srcRow = table.Rows[r];
            for (int c = 0; c < table.Headers.Count; c++)
            {
                int col1 = c + 1;
                string raw = c < srcRow.Count
                    ? MarkdownOutlineAndStatsHelper.FlattenInlinesToPlainText(srcRow[c].Inlines).Trim()
                    : string.Empty;
                TextAlignment? colAlign = ResolveColumnAlignment(table.Alignments, c);
                WriteTypedCell(ws, row1, col1, raw, colAlign);
            }
        }
    }

    private static TextAlignment? ResolveColumnAlignment(IReadOnlyList<MarkdownTableColumnAlignment> alignments, int colIndex) =>
        colIndex < alignments.Count
            ? alignments[colIndex] switch
            {
                MarkdownTableColumnAlignment.Left => TextAlignment.Left,
                MarkdownTableColumnAlignment.Center => TextAlignment.Center,
                MarkdownTableColumnAlignment.Right => TextAlignment.Right,
                _ => null
            }
            : null;

    private static void WriteTypedCell(WorksheetBuilder ws, int row1, int col1, string raw, TextAlignment? alignment)
    {
        if (string.IsNullOrEmpty(raw))
        {
            ws.Cell(row1, col1, c =>
            {
                c.Text(string.Empty);
                if (alignment.HasValue) c.Align(alignment.Value);
            });
            return;
        }

        if (IsSafeSpreadsheetFormula(raw))
        {
            ws.Cell(row1, col1, c =>
            {
                c.Formula(raw);
                if (alignment.HasValue) c.Align(alignment.Value);
            });
            return;
        }

        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long longVal))
        {
            ws.Cell(row1, col1, c =>
            {
                c.Integer(longVal);
                if (alignment.HasValue) c.Align(alignment.Value);
            });
            return;
        }

        if (double.TryParse(raw, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double dblVal) &&
            !double.IsNaN(dblVal) && !double.IsInfinity(dblVal))
        {
            ws.Cell(row1, col1, c =>
            {
                c.Number(dblVal);
                if (alignment.HasValue) c.Align(alignment.Value);
            });
            return;
        }

        if (bool.TryParse(raw, out bool boolVal))
        {
            ws.Cell(row1, col1, c =>
            {
                c.Boolean(boolVal);
                if (alignment.HasValue) c.Align(alignment.Value);
            });
            return;
        }

        ws.Cell(row1, col1, c =>
        {
            c.Text(raw);
            if (alignment.HasValue) c.Align(alignment.Value);
        });
    }

    private static bool IsSafeSpreadsheetFormula(string raw)
    {
        if (raw.Length < 2 || raw[0] != '=')
        {
            return false;
        }

        // Reject DDE command pipes (e.g. =cmd|' /C calc'!A0) and control characters.
        if (raw.IndexOfAny(['|', '\0', '\r', '\n']) >= 0)
        {
            return false;
        }

        ReadOnlySpan<char> body = raw.AsSpan(1).Trim();
        if (body.IsEmpty)
        {
            return false;
        }

        char first = body[0];
        if (first is '(' or '+' or '-' || char.IsAsciiDigit(first))
        {
            return body.Length >= 2 || char.IsAsciiDigit(first);
        }

        if (char.IsAsciiLetter(first) || first is '_' or '$')
        {
            // Must look like a function call FUNC(...) or cell/sheet reference (e.g. A1, $B$2, Sheet1!A1).
            if (body.Contains('(') && body.EndsWith(")", StringComparison.Ordinal))
            {
                return true;
            }

            if (body.Contains('!'))
            {
                return true;
            }

            int idx = 0;
            if (body[idx] == '$') idx++;
            int letterCount = 0;
            while (idx < body.Length && char.IsAsciiLetter(body[idx]))
            {
                letterCount++;
                idx++;
            }
            if (letterCount is >= 1 and <= 3 && idx < body.Length)
            {
                if (body[idx] == '$') idx++;
                int digitCount = 0;
                while (idx < body.Length && char.IsAsciiDigit(body[idx]))
                {
                    digitCount++;
                    idx++;
                }
                if (digitCount >= 1)
                {
                    return idx == body.Length || body[idx] is '+' or '-' or '*' or '/' or '^' or '&' or ':' or '<' or '>' or '=';
                }
            }
        }

        return false;
    }

    private static string MakeUniqueSheetName(string candidate, HashSet<string> used)
    {
        var sb = new StringBuilder(31);
        foreach (char ch in candidate)
        {
            if (ch is '\\' or '/' or '?' or '*' or '[' or ']' or ':')
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(ch);
            }
        }

        string cleaned = sb.ToString().Trim('\'', ' ');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "Sheet";
        }

        if (cleaned.Length > 31)
        {
            cleaned = cleaned[..31].TrimEnd();
        }

        string unique = cleaned;
        int suffix = 2;
        while (!used.Add(unique))
        {
            string tag = $"_{suffix++}";
            int maxPrefix = Math.Max(1, 31 - tag.Length);
            unique = (cleaned.Length > maxPrefix ? cleaned[..maxPrefix] : cleaned) + tag;
        }

        return unique;
    }
}
