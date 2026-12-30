using System;
using System.Collections.Generic;
using System.Text;

namespace Morion.Document.Spreadsheet;

internal static class SpreadsheetReferenceHelper
{
    public static string ColumnIndexToName(int col1Based) =>
        A1Notation.ColumnIndexToName(col1Based);

    public static int ColumnNameToIndex(string colName) =>
        A1Notation.ColumnNameToIndex(colName);

    public static string ToCellRef(int row1Based, int col1Based) =>
        A1Notation.ToCellAddress(row1Based, col1Based);

    public static (int Row1Based, int Col1Based) ParseCellRef(string a1Ref)
    {
        A1CellAddress cell = A1Notation.ParseCell(a1Ref);
        return (cell.Row, cell.Column);
    }

    public static string SanitizeSheetName(string? name, ISet<string> usedNames, int fallbackIndex)
    {
        string cleaned = string.IsNullOrEmpty(name) ? string.Empty : OoxmlXmlSecurity.StripInvalidXmlChars(name);
        string raw = string.IsNullOrWhiteSpace(cleaned) ? $"Sheet{fallbackIndex}" : cleaned.Trim();
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (c is '[' or ']' or '*' or '/' or '\\' or '?' or ':')
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(c);
            }
        }

        string candidate = sb.ToString().Trim('\'');
        if (candidate.Length > 31)
        {
            candidate = candidate[..31].TrimEnd('\'');
        }

        if (candidate.Length == 0)
        {
            candidate = $"Sheet{fallbackIndex}";
        }

        string unique = candidate;
        int suffix = 2;
        while (!usedNames.Add(unique))
        {
            string sfx = $"_{suffix++}";
            int maxBase = Math.Max(1, 31 - sfx.Length);
            unique = (candidate.Length > maxBase ? candidate[..maxBase] : candidate) + sfx;
        }

        return unique;
    }
}
