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
        if (!(first is '(' or '+' or '-' or '\'' or '_' or '$' || char.IsAsciiLetterOrDigit(first)))
        {
            return false;
        }

        return AreParenthesesBalanced(body)
            && !ContainsDangerousExternalFormulaFunction(body)
            && IsValidSpreadsheetFormulaExpression(body);
    }

    private static bool TrySkipSingleQuotedSheetLiteral(ReadOnlySpan<char> expr, int start, out int closingQuoteIndex)
    {
        int j = start + 1;
        while (j < expr.Length)
        {
            if (expr[j] == '\'')
            {
                if (j + 1 < expr.Length && expr[j + 1] == '\'')
                {
                    j += 2;
                    continue;
                }

                closingQuoteIndex = j;
                return j > start + 1;
            }

            j++;
        }

        closingQuoteIndex = start;
        return false;
    }

    private static bool ContainsDangerousExternalFormulaFunction(ReadOnlySpan<char> expr)
    {
        bool inQuotes = false;
        for (int i = 0; i < expr.Length; i++)
        {
            char c = expr[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < expr.Length && expr[i + 1] == '"')
                {
                    i++;
                    continue;
                }

                inQuotes = !inQuotes;
                continue;
            }

            if (!inQuotes && c == '\'')
            {
                if (TrySkipSingleQuotedSheetLiteral(expr, i, out int closeIdx))
                {
                    i = closeIdx;
                }

                continue;
            }

            if (inQuotes || !(char.IsAsciiLetter(c) || c == '_'))
            {
                continue;
            }

            int start = i;
            while (i < expr.Length && (char.IsAsciiLetterOrDigit(expr[i]) || expr[i] is '_' or '.'))
            {
                i++;
            }

            int afterIdent = i;
            while (afterIdent < expr.Length && char.IsWhiteSpace(expr[afterIdent]))
            {
                afterIdent++;
            }

            if (afterIdent < expr.Length && expr[afterIdent] == '(')
            {
                ReadOnlySpan<char> ident = expr[start..i];
                while (true)
                {
                    if (ident.StartsWith("_xlfn.", StringComparison.OrdinalIgnoreCase) ||
                        ident.StartsWith("_xlws.", StringComparison.OrdinalIgnoreCase))
                    {
                        ident = ident[6..];
                    }
                    else if (ident.StartsWith("_xludf.", StringComparison.OrdinalIgnoreCase))
                    {
                        ident = ident[7..];
                    }
                    else if (ident.StartsWith("_xll.", StringComparison.OrdinalIgnoreCase))
                    {
                        ident = ident[5..];
                    }
                    else
                    {
                        break;
                    }
                }

                if (IsDangerousExternalFormulaFunction(ident))
                {
                    return true;
                }
            }

            i--;
        }

        return false;
    }

    private static bool AreParenthesesBalanced(ReadOnlySpan<char> expr)
    {
        int depth = 0;
        bool inQuotes = false;
        for (int i = 0; i < expr.Length; i++)
        {
            char c = expr[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < expr.Length && expr[i + 1] == '"')
                {
                    i++;
                    continue;
                }

                inQuotes = !inQuotes;
                continue;
            }

            if (inQuotes) continue;
            if (c == '\'')
            {
                if (!TrySkipSingleQuotedSheetLiteral(expr, i, out int closeIdx))
                {
                    return false;
                }

                i = closeIdx;
                continue;
            }

            if (c == '(') depth++;
            else if (c == ')')
            {
                depth--;
                if (depth < 0) return false;
            }
        }

        return !inQuotes && depth == 0;
    }

    private static bool IsDangerousExternalFormulaFunction(ReadOnlySpan<char> name) =>
        name.Equals("WEBSERVICE", StringComparison.OrdinalIgnoreCase)
        || name.Equals("EXEC", StringComparison.OrdinalIgnoreCase)
        || name.Equals("CALL", StringComparison.OrdinalIgnoreCase)
        || name.Equals("REGISTER", StringComparison.OrdinalIgnoreCase)
        || name.Equals("REGISTER.ID", StringComparison.OrdinalIgnoreCase)
        || name.Equals("RTD", StringComparison.OrdinalIgnoreCase)
        || name.Equals("SQL.REQUEST", StringComparison.OrdinalIgnoreCase);

    private static bool IsValidSpreadsheetFormulaExpression(ReadOnlySpan<char> expr)
    {
        bool expectOperand = true;
        int operandCount = 0;
        int parenDepth = 0;
        int i = 0;

        while (i < expr.Length)
        {
            while (i < expr.Length && char.IsWhiteSpace(expr[i])) i++;
            if (i >= expr.Length) break;

            char c = expr[i];
            if (expectOperand)
            {
                if (c is '+' or '-')
                {
                    i++;
                    continue;
                }

                if (c == '(')
                {
                    parenDepth++;
                    i++;
                    continue;
                }

                if (c == '"')
                {
                    i++;
                    bool closedQuote = false;
                    while (i < expr.Length)
                    {
                        if (expr[i] == '"')
                        {
                            i++;
                            if (i < expr.Length && expr[i] == '"') { i++; continue; }
                            closedQuote = true;
                            break;
                        }
                        i++;
                    }
                    if (!closedQuote) return false;
                    expectOperand = false;
                    operandCount++;
                    continue;
                }

                if (char.IsAsciiDigit(c) || (c == '.' && i + 1 < expr.Length && char.IsAsciiDigit(expr[i + 1])))
                {
                    bool hasDot = false;
                    while (i < expr.Length && (char.IsAsciiDigit(expr[i]) || (!hasDot && expr[i] == '.')))
                    {
                        if (expr[i] == '.') hasDot = true;
                        i++;
                    }

                    if (i < expr.Length && expr[i] is 'e' or 'E')
                    {
                        i++;
                        if (i < expr.Length && expr[i] is '+' or '-') i++;
                        int expStart = i;
                        while (i < expr.Length && char.IsAsciiDigit(expr[i])) i++;
                        if (i == expStart) return false;
                    }

                    if (i < expr.Length && (char.IsAsciiLetter(expr[i]) || expr[i] is '_' or '.'))
                    {
                        return false;
                    }

                    expectOperand = false;
                    operandCount++;
                    continue;
                }

                if (c == '\'')
                {
                    if (!TrySkipSingleQuotedSheetLiteral(expr, i, out int closeIdx)) return false;
                    i = closeIdx + 1;
                    if (i >= expr.Length || expr[i] != '!') return false;
                    i++;
                    if (!TryConsumeCellOrColumnRef(expr, i, out int afterSheetRef)) return false;
                    i = afterSheetRef;
                    expectOperand = false;
                    operandCount++;
                    continue;
                }

                if (c == '$')
                {
                    if (!TryConsumeCellOrColumnRef(expr, i, out int afterAbsRef)) return false;
                    i = afterAbsRef;
                    expectOperand = false;
                    operandCount++;
                    continue;
                }

                if (char.IsAsciiLetter(c) || c == '_')
                {
                    int start = i;
                    while (i < expr.Length && (char.IsAsciiLetterOrDigit(expr[i]) || expr[i] is '_' or '.')) i++;
                    ReadOnlySpan<char> ident = expr[start..i];

                    if (i < expr.Length && expr[i] == '(')
                    {
                        i++;
                        while (i < expr.Length && char.IsWhiteSpace(expr[i])) i++;
                        if (i < expr.Length && expr[i] == ')')
                        {
                            i++;
                            expectOperand = false;
                            operandCount++;
                        }
                        else
                        {
                            parenDepth++;
                        }
                        continue;
                    }

                    if (i < expr.Length && expr[i] == '!')
                    {
                        i++;
                        if (!TryConsumeCellOrColumnRef(expr, i, out int afterRef)) return false;
                        i = afterRef;
                        expectOperand = false;
                        operandCount++;
                        continue;
                    }

                    if (ident.Equals("TRUE", StringComparison.OrdinalIgnoreCase) ||
                        ident.Equals("FALSE", StringComparison.OrdinalIgnoreCase))
                    {
                        expectOperand = false;
                        operandCount++;
                        continue;
                    }

                    if (TryConsumeCellOrColumnRef(expr, start, out int cellEnd) && cellEnd == i)
                    {
                        expectOperand = false;
                        operandCount++;
                        continue;
                    }

                    return false;
                }

                return false;
            }

            if (c == ')')
            {
                if (parenDepth == 0) return false;
                parenDepth--;
                i++;
                continue;
            }

            if (c == '%')
            {
                i++;
                continue;
            }

            if (c is ',' or ';')
            {
                if (parenDepth == 0) return false;
                i++;
                expectOperand = true;
                continue;
            }

            if (c is '+' or '-' or '*' or '/' or '^' or '&' or ':')
            {
                i++;
                expectOperand = true;
                continue;
            }

            if (c is '<' or '>' or '=')
            {
                i++;
                if (i < expr.Length && ((c == '<' && expr[i] is '=' or '>') || (c == '>' && expr[i] == '=')))
                {
                    i++;
                }
                expectOperand = true;
                continue;
            }

            return false;
        }

        return !expectOperand && operandCount > 0 && parenDepth == 0;
    }

    private static bool TryConsumeCellOrColumnRef(ReadOnlySpan<char> body, int start, out int end)
    {
        if (TryConsumeCellReference(body, start, out end))
        {
            return true;
        }

        int idx = start;
        if (idx < body.Length && body[idx] == '$') idx++;
        int letters = 0;
        while (idx < body.Length && char.IsAsciiLetter(body[idx]))
        {
            letters++;
            idx++;
        }

        bool isColumnRangeBound = (idx < body.Length && body[idx] == ':') || (start > 0 && body[start - 1] == ':');
        if (letters is >= 1 and <= 3 && isColumnRangeBound)
        {
            end = idx;
            return true;
        }

        end = start;
        return false;
    }

    private static bool TryConsumeCellReference(ReadOnlySpan<char> body, int start, out int end)
    {
        end = start;
        int idx = start;
        if (idx < body.Length && body[idx] == '$') idx++;
        int letterCount = 0;
        while (idx < body.Length && char.IsAsciiLetter(body[idx]))
        {
            letterCount++;
            idx++;
        }

        if (letterCount is < 1 or > 3 || idx >= body.Length)
        {
            return false;
        }

        if (body[idx] == '$') idx++;
        int digitCount = 0;
        while (idx < body.Length && char.IsAsciiDigit(body[idx]))
        {
            digitCount++;
            idx++;
        }

        if (digitCount < 1)
        {
            return false;
        }

        end = idx;
        return true;
    }

    private static string MakeUniqueSheetName(string candidate, HashSet<string> used)
    {
        var sb = new StringBuilder(31);
        foreach (char ch in candidate)
        {
            if (ch < 0x20)
            {
                continue;
            }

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
        if (cleaned.Length > 31)
        {
            cleaned = cleaned[..31].Trim('\'', ' ');
        }

        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "Sheet";
        }

        string unique = cleaned;
        int suffix = 2;
        while (!used.Add(unique))
        {
            string tag = $"_{suffix++}";
            int maxPrefix = Math.Max(1, 31 - tag.Length);
            string prefix = (cleaned.Length > maxPrefix ? cleaned[..maxPrefix] : cleaned).TrimEnd('\'', ' ');
            if (string.IsNullOrEmpty(prefix))
            {
                prefix = "Sheet";
            }

            unique = prefix + tag;
        }

        return unique;
    }
}
