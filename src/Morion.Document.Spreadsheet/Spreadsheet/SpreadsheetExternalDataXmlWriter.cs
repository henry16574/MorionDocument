using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal static class SpreadsheetExternalDataXmlWriter
{
    internal const string RelExternalLink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLink";
    internal const string RelExternalLinkPath = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/externalLinkPath";
    internal const string RelConnections = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/connections";
    internal const string RelQueryTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/queryTable";

    internal const string CtExternalLink = "application/vnd.openxmlformats-officedocument.spreadsheetml.externalLink+xml";
    internal const string CtConnections = "application/vnd.openxmlformats-officedocument.spreadsheetml.connections+xml";
    internal const string CtQueryTable = "application/vnd.openxmlformats-officedocument.spreadsheetml.queryTable+xml";

    internal static List<string> EmitExternalLinks(
        IReadOnlyList<ExcelExternalLinkOptions> links,
        OpcPackageWriter pkg,
        XNamespace s,
        XNamespace r)
    {
        var relIds = new List<string>(links.Count);
        for (int i = 0; i < links.Count; i++)
        {
            int num = i + 1;
            ExcelExternalLinkOptions link = links[i];
            string linkPart = $"xl/externalLinks/externalLink{num.ToString(CultureInfo.InvariantCulture)}.xml";
            string targetPath = OoxmlXmlSecurity.StripInvalidXmlChars(
                string.IsNullOrWhiteSpace(link.TargetPath) ? $"ExternalBook{num}.xlsx" : link.TargetPath.Trim());

            string pathRid = pkg.AddRelationship(linkPart, RelExternalLinkPath, targetPath, isExternal: true);
            XDocument linkDoc = BuildExternalLinkXml(link, pathRid, s, r);
            pkg.AddXmlPart(linkPart, linkDoc, CtExternalLink);

            string wbRid = pkg.AddRelationship(
                "xl/workbook.xml",
                RelExternalLink,
                $"externalLinks/externalLink{num.ToString(CultureInfo.InvariantCulture)}.xml");
            relIds.Add(wbRid);
        }

        return relIds;
    }

    internal static XDocument BuildExternalLinkXml(
        ExcelExternalLinkOptions link,
        string pathRelId,
        XNamespace s,
        XNamespace r)
    {
        var extBook = new XElement(s + "externalBook", new XAttribute(r + "id", pathRelId));

        var orderedSheets = new List<string>(link.SheetNames);
        foreach (string cachedSheet in link.CachedCellsBySheet.Keys)
        {
            if (!orderedSheets.Exists(existing => string.Equals(existing, cachedSheet, StringComparison.OrdinalIgnoreCase)))
            {
                orderedSheets.Add(cachedSheet);
            }
        }

        if (orderedSheets.Count > 0)
        {
            var sheetNamesEl = new XElement(s + "sheetNames");
            for (int i = 0; i < orderedSheets.Count; i++)
            {
                sheetNamesEl.Add(new XElement(s + "sheetName",
                    new XAttribute("val", OoxmlXmlSecurity.StripInvalidXmlChars(orderedSheets[i]))));
            }
            extBook.Add(sheetNamesEl);
        }

        if (link.DefinedNames.Count > 0)
        {
            var defNamesEl = new XElement(s + "definedNames");
            for (int i = 0; i < link.DefinedNames.Count; i++)
            {
                (string name, string? refersTo, int? sheetId) = link.DefinedNames[i];
                var dn = new XElement(s + "definedName",
                    new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(name)));
                if (!string.IsNullOrWhiteSpace(refersTo))
                    dn.Add(new XAttribute("refersTo", OoxmlXmlSecurity.StripInvalidXmlChars(refersTo)));
                if (sheetId.HasValue && sheetId.Value >= 0)
                    dn.Add(new XAttribute("sheetId", sheetId.Value.ToString(CultureInfo.InvariantCulture)));
                defNamesEl.Add(dn);
            }
            extBook.Add(defNamesEl);
        }

        if (link.CachedCellsBySheet.Count > 0)
        {
            var sheetDataSet = new XElement(s + "sheetDataSet");
            for (int sheetIdx = 0; sheetIdx < orderedSheets.Count; sheetIdx++)
            {
                if (!link.CachedCellsBySheet.TryGetValue(orderedSheets[sheetIdx], out List<ExcelExternalLinkCellValue>? cells) ||
                    cells.Count == 0)
                {
                    continue;
                }

                var sheetDataEl = new XElement(s + "sheetData",
                    new XAttribute("sheetId", sheetIdx.ToString(CultureInfo.InvariantCulture)));

                var byRow = new SortedDictionary<int, List<(int Col, string CellRef, object? Value)>>();
                for (int c = 0; c < cells.Count; c++)
                {
                    (int rowNum, int colNum) = SpreadsheetReferenceHelper.ParseCellRef(cells[c].CellRef);
                    if (!byRow.TryGetValue(rowNum, out List<(int Col, string CellRef, object? Value)>? rowList))
                    {
                        rowList = new List<(int, string, object?)>();
                        byRow[rowNum] = rowList;
                    }
                    rowList.Add((colNum, SpreadsheetReferenceHelper.ToCellRef(rowNum, colNum), cells[c].Value));
                }

                foreach (KeyValuePair<int, List<(int Col, string CellRef, object? Value)>> kvp in byRow)
                {
                    kvp.Value.Sort(static (a, b) => a.Col.CompareTo(b.Col));
                    var rowEl = new XElement(s + "row", new XAttribute("r", kvp.Key.ToString(CultureInfo.InvariantCulture)));
                    for (int k = 0; k < kvp.Value.Count; k++)
                    {
                        (_, string a1, object? val) = kvp.Value[k];
                        rowEl.Add(BuildExternalCellElement(a1, val, s));
                    }
                    sheetDataEl.Add(rowEl);
                }

                sheetDataSet.Add(sheetDataEl);
            }

            if (sheetDataSet.HasElements)
            {
                extBook.Add(sheetDataSet);
            }
        }

        var root = new XElement(s + "externalLink",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName),
            extBook);
        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XElement BuildExternalCellElement(string cellRef, object? value, XNamespace s)
    {
        var cell = new XElement(s + "cell", new XAttribute("r", cellRef));
        switch (value)
        {
            case null:
                return cell;
            case bool b:
                cell.Add(new XAttribute("t", "b"), new XElement(s + "v", b ? "1" : "0"));
                return cell;
            case int i:
                cell.Add(new XAttribute("t", "n"), new XElement(s + "v", i.ToString(CultureInfo.InvariantCulture)));
                return cell;
            case long l:
                cell.Add(new XAttribute("t", "n"), new XElement(s + "v", l.ToString(CultureInfo.InvariantCulture)));
                return cell;
            case double d when double.IsFinite(d):
                cell.Add(new XAttribute("t", "n"), new XElement(s + "v", d.ToString("G17", CultureInfo.InvariantCulture)));
                return cell;
            case float f when float.IsFinite(f):
                cell.Add(new XAttribute("t", "n"), new XElement(s + "v", f.ToString("G9", CultureInfo.InvariantCulture)));
                return cell;
            case decimal m:
                cell.Add(new XAttribute("t", "n"), new XElement(s + "v", m.ToString(CultureInfo.InvariantCulture)));
                return cell;
            case DateTime dt:
                cell.Add(new XAttribute("t", "n"), new XElement(s + "v", ExcelDateHelper.ToExcelSerial(dt).ToString("G17", CultureInfo.InvariantCulture)));
                return cell;
            case string str when str.Length > 1 && str[0] == '#' && (str[^1] == '!' || str[^1] == '?' || string.Equals(str, "#N/A", StringComparison.OrdinalIgnoreCase)):
                cell.Add(new XAttribute("t", "e"), new XElement(s + "v", str));
                return cell;
            default:
                string text = OoxmlXmlSecurity.StripInvalidXmlChars(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
                cell.Add(new XAttribute("t", "str"), new XElement(s + "v", text));
                return cell;
        }
    }

    internal static void EmitConnections(
        IReadOnlyList<ExcelConnectionOptions> connections,
        OpcPackageWriter pkg,
        XNamespace s)
    {
        if (connections.Count == 0) return;

        XDocument doc = BuildConnectionsXml(connections, s);
        pkg.AddXmlPart("xl/connections.xml", doc, CtConnections);
        pkg.AddRelationship("xl/workbook.xml", RelConnections, "connections.xml");
    }

    internal static XDocument BuildConnectionsXml(IReadOnlyList<ExcelConnectionOptions> connections, XNamespace s)
    {
        var root = new XElement(s + "connections",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName));

        int nextAutoId = 1;
        var usedIds = new HashSet<int>();
        for (int i = 0; i < connections.Count; i++)
        {
            if (connections[i].Id > 0) usedIds.Add(connections[i].Id);
        }

        for (int i = 0; i < connections.Count; i++)
        {
            ExcelConnectionOptions conn = connections[i];
            int id = conn.Id;
            if (id <= 0)
            {
                while (usedIds.Contains(nextAutoId)) nextAutoId++;
                id = nextAutoId++;
                usedIds.Add(id);
            }

            root.Add(BuildConnectionElement(conn, id, s));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XElement BuildConnectionElement(ExcelConnectionOptions conn, int resolvedId, XNamespace s)
    {
        string name = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(conn.Name) ? $"Connection{resolvedId.ToString(CultureInfo.InvariantCulture)}" : conn.Name.Trim());

        var el = new XElement(s + "connection",
            new XAttribute("id", resolvedId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("name", name));

        if (!string.IsNullOrWhiteSpace(conn.Description))
            el.Add(new XAttribute("description", OoxmlXmlSecurity.StripInvalidXmlChars(conn.Description.Trim())));

        el.Add(new XAttribute("type", ((int)conn.Type).ToString(CultureInfo.InvariantCulture)));
        el.Add(new XAttribute("refreshedVersion", "6"));
        if (conn.Background) el.Add(new XAttribute("background", "1"));
        if (conn.RefreshOnLoad) el.Add(new XAttribute("refreshOnLoad", "1"));
        if (conn.SaveData) el.Add(new XAttribute("saveData", "1"));

        // Strict CT_Connection child order: dbPr, olapPr, webPr, textPr
        if (!string.IsNullOrWhiteSpace(conn.ConnectionString) || !string.IsNullOrWhiteSpace(conn.Command))
        {
            var dbPr = new XElement(s + "dbPr",
                new XAttribute("connection", OoxmlXmlSecurity.StripInvalidXmlChars(conn.ConnectionString ?? string.Empty)));
            if (!string.IsNullOrWhiteSpace(conn.Command))
                dbPr.Add(new XAttribute("command", OoxmlXmlSecurity.StripInvalidXmlChars(conn.Command)));
            el.Add(dbPr);
        }

        if (!string.IsNullOrWhiteSpace(conn.Url))
        {
            el.Add(new XElement(s + "webPr",
                new XAttribute("url", OoxmlXmlSecurity.StripInvalidXmlChars(conn.Url.Trim()))));
        }

        if (!string.IsNullOrWhiteSpace(conn.SourceFile))
        {
            el.Add(new XElement(s + "textPr",
                new XAttribute("sourceFile", OoxmlXmlSecurity.StripInvalidXmlChars(conn.SourceFile.Trim()))));
        }

        return el;
    }

    internal static void EmitWorksheetQueryTables(
        WorksheetBuilder ws,
        string sheetPart,
        OpcPackageWriter pkg,
        ref int queryTableCounter,
        XNamespace s)
    {
        for (int i = 0; i < ws.QueryTables.Count; i++)
        {
            queryTableCounter++;
            ExcelQueryTableOptions qt = ws.QueryTables[i];
            string qtPart = $"xl/queryTables/queryTable{queryTableCounter.ToString(CultureInfo.InvariantCulture)}.xml";
            XDocument qtDoc = BuildQueryTableXml(qt, queryTableCounter, s);
            pkg.AddXmlPart(qtPart, qtDoc, CtQueryTable);
            pkg.AddRelationship(
                sheetPart,
                RelQueryTable,
                $"../queryTables/queryTable{queryTableCounter.ToString(CultureInfo.InvariantCulture)}.xml");
        }
    }

    internal static XDocument BuildQueryTableXml(ExcelQueryTableOptions qt, int sequenceNumber, XNamespace s)
    {
        string name = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(qt.Name) ? $"QueryTable{sequenceNumber.ToString(CultureInfo.InvariantCulture)}" : qt.Name.Trim());
        string growShrink = qt.GrowShrinkType is "insertDelete" or "insertClear" or "overwriteClear"
            ? qt.GrowShrinkType
            : "insertDelete";

        var root = new XElement(s + "queryTable",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName),
            new XAttribute("name", name),
            new XAttribute("headers", qt.Headers ? "1" : "0"),
            new XAttribute("backgroundRefresh", qt.BackgroundRefresh ? "1" : "0"),
            new XAttribute("refreshOnLoad", qt.RefreshOnLoad ? "1" : "0"),
            new XAttribute("growShrinkType", growShrink),
            new XAttribute("preserveFormatting", qt.PreserveFormatting ? "1" : "0"),
            new XAttribute("adjustColumnWidth", qt.AdjustColumnWidth ? "1" : "0"),
            new XAttribute("connectionId", Math.Max(1, qt.ConnectionId).ToString(CultureInfo.InvariantCulture)));

        if (qt.Fields.Count > 0)
        {
            var fieldsEl = new XElement(s + "queryTableFields",
                new XAttribute("count", qt.Fields.Count.ToString(CultureInfo.InvariantCulture)));
            for (int i = 0; i < qt.Fields.Count; i++)
            {
                ExcelQueryTableFieldOptions f = qt.Fields[i];
                var fEl = new XElement(s + "queryTableField",
                    new XAttribute("id", (i + 1).ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(f.Name)));
                if (!f.DataBound) fEl.Add(new XAttribute("dataBound", "0"));
                if (f.FillFormulas) fEl.Add(new XAttribute("fillFormulas", "1"));
                if (f.TableColumnId.HasValue && f.TableColumnId.Value > 0)
                    fEl.Add(new XAttribute("tableColumnId", f.TableColumnId.Value.ToString(CultureInfo.InvariantCulture)));
                fieldsEl.Add(fEl);
            }

            root.Add(new XElement(s + "queryTableRefresh",
                new XAttribute("nextId", (qt.Fields.Count + 1).ToString(CultureInfo.InvariantCulture)),
                fieldsEl));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }
}
