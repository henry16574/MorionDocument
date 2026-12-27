using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

public static partial class WorkbookReader
{
    private const string RelTypeTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";
    private const string StrictRelTypeTable = "http://purl.oclc.org/ooxml/officeDocument/relationships/table";

    internal static IReadOnlyList<SpreadsheetDefinedName> ParseWorkbookDefinedNames(XDocument wbDoc)
    {
        XElement? root = wbDoc.Root;
        if (root is null)
        {
            return Array.Empty<SpreadsheetDefinedName>();
        }

        List<SpreadsheetDefinedName>? list = null;
        foreach (XElement container in root.Elements())
        {
            if (container.Name.LocalName != "definedNames")
            {
                continue;
            }

            foreach (XElement defEl in container.Elements())
            {
                if (defEl.Name.LocalName != "definedName")
                {
                    continue;
                }

                string? name = (string?)defEl.Attribute("name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                string formula = defEl.Value.Trim();
                int? localSheetId = int.TryParse(
                    (string?)defEl.Attribute("localSheetId"),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int parsedId)
                    ? parsedId
                    : null;

                list ??= new List<SpreadsheetDefinedName>();
                list.Add(new SpreadsheetDefinedName(name.Trim(), formula, localSheetId));
            }
        }

        return list is not null ? list : Array.Empty<SpreadsheetDefinedName>();
    }

    internal static IReadOnlyList<SpreadsheetTableMetadata> ParseWorkbookTables(
        Dictionary<string, ZipArchiveEntry> entryMap,
        IReadOnlyList<WorksheetReadData> sheets,
        Dictionary<string, List<string>>? worksheetTableRelIds = null,
        ZipEntryBudget? budget = null)
    {
        if (sheets.Count == 0)
        {
            return Array.Empty<SpreadsheetTableMetadata>();
        }

        List<SpreadsheetTableMetadata>? tables = null;
        var seenTableParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < sheets.Count; i++)
        {
            WorksheetReadData sheet = sheets[i];
            string relsPath = BuildPartRelsPath(sheet.PartPath);
            if (!entryMap.TryGetValue(relsPath, out ZipArchiveEntry? relsEntry))
            {
                continue;
            }

            XDocument relsDoc;
            using (Stream rs = OpenBoundedEntryStream(relsEntry, budget))
            {
                relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(rs);
            }

            string baseDir = GetPartDirectory(sheet.PartPath);
            HashSet<string>? allowedRelIds = null;
            if (worksheetTableRelIds is not null &&
                worksheetTableRelIds.TryGetValue(sheet.PartPath, out List<string>? idList) &&
                idList.Count > 0)
            {
                allowedRelIds = new HashSet<string>(idList, StringComparer.Ordinal);
            }

            foreach (XElement rel in relsDoc.Descendants())
            {
                if (rel.Name.LocalName != "Relationship")
                {
                    continue;
                }

                string? id = (string?)rel.Attribute("Id");
                string? target = (string?)rel.Attribute("Target");
                string? type = (string?)rel.Attribute("Type");
                if (string.IsNullOrWhiteSpace(target))
                {
                    continue;
                }

                bool isTableType = string.Equals(type, RelTypeTable, StringComparison.OrdinalIgnoreCase) ||
                                   string.Equals(type, StrictRelTypeTable, StringComparison.OrdinalIgnoreCase) ||
                                   (type is not null && type.EndsWith("/table", StringComparison.OrdinalIgnoreCase));
                if (!isTableType)
                {
                    continue;
                }

                if (allowedRelIds is not null && (string.IsNullOrEmpty(id) || !allowedRelIds.Contains(id)))
                {
                    continue;
                }

                string tablePartPath = OoxmlPackageValidator.ResolveTargetPath(baseDir, target);
                if (!seenTableParts.Add(tablePartPath))
                {
                    continue;
                }

                if (!entryMap.TryGetValue(tablePartPath, out ZipArchiveEntry? tableEntry))
                {
                    continue;
                }

                SpreadsheetTableMetadata? parsed = ParseTablePart(tableEntry, sheet.Name, budget);
                if (parsed is not null)
                {
                    tables ??= new List<SpreadsheetTableMetadata>();
                    tables.Add(parsed);
                }
            }
        }

        return tables is not null ? tables : Array.Empty<SpreadsheetTableMetadata>();
    }

    private static SpreadsheetTableMetadata? ParseTablePart(
        ZipArchiveEntry tableEntry,
        string sheetName,
        ZipEntryBudget? budget)
    {
        XDocument doc;
        using (Stream s = OpenBoundedEntryStream(tableEntry, budget))
        {
            doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
        }

        XElement? root = doc.Root;
        if (root is null || root.Name.LocalName != "table")
        {
            return null;
        }

        string? name = (string?)root.Attribute("name") ?? (string?)root.Attribute("displayName");
        string? refA1 = (string?)root.Attribute("ref");
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(refA1))
        {
            return null;
        }

        bool hasHeaderRow = true;
        string? headerRowCountAttr = (string?)root.Attribute("headerRowCount");
        if (!string.IsNullOrWhiteSpace(headerRowCountAttr) &&
            int.TryParse(headerRowCountAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int headerRows))
        {
            hasHeaderRow = headerRows > 0;
        }

        bool hasTotalsRow = false;
        string? totalsRowCountAttr = (string?)root.Attribute("totalsRowCount");
        if (!string.IsNullOrWhiteSpace(totalsRowCountAttr) &&
            int.TryParse(totalsRowCountAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int totalsRows))
        {
            hasTotalsRow = totalsRows > 0;
        }

        var columns = new List<string>();
        foreach (XElement child in root.Elements())
        {
            if (child.Name.LocalName != "tableColumns")
            {
                continue;
            }

            foreach (XElement colEl in child.Elements())
            {
                if (colEl.Name.LocalName != "tableColumn")
                {
                    continue;
                }

                string colName = ((string?)colEl.Attribute("name") ?? string.Empty).Trim();
                columns.Add(colName);
            }
        }

        return new SpreadsheetTableMetadata(
            name.Trim(),
            sheetName,
            refA1.Trim(),
            columns,
            hasHeaderRow,
            hasTotalsRow);
    }

    private static string BuildPartRelsPath(string partPath)
    {
        string normalized = partPath.Replace('\\', '/').TrimStart('/');
        int slash = normalized.LastIndexOf('/');
        if (slash < 0)
        {
            return "_rels/" + normalized + ".rels";
        }

        string dir = normalized[..slash];
        string file = normalized[(slash + 1)..];
        return $"{dir}/_rels/{file}.rels";
    }

    private static string GetPartDirectory(string partPath)
    {
        string normalized = partPath.Replace('\\', '/').TrimStart('/');
        int slash = normalized.LastIndexOf('/');
        return slash < 0 ? string.Empty : normalized[..slash];
    }
}
