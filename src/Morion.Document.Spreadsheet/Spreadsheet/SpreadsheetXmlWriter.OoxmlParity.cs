using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document.Spreadsheet;

internal static partial class SpreadsheetXmlWriter
{
    internal sealed class RichSharedStringsTable
    {
        private readonly List<object> _entries = new(32); // string or IReadOnlyList<ExcelRichTextRun>
        private readonly Dictionary<string, int> _plainIndex = new(32, StringComparer.Ordinal);
        private bool _hasRichText;

        public int Count => _entries.Count;
        public bool HasRichText => _hasRichText;

        public int AddPlain(string? rawText)
        {
            string raw = rawText ?? string.Empty;
            if (_plainIndex.TryGetValue(raw, out int existingIdx))
            {
                return existingIdx;
            }

            string clean = SanitizeXmlFast(raw);
            if (!ReferenceEquals(clean, raw) && _plainIndex.TryGetValue(clean, out existingIdx))
            {
                return existingIdx;
            }

            int idx = _entries.Count;
            _entries.Add(clean);
            _plainIndex[clean] = idx;
            return idx;
        }

        public int AddRichText(IReadOnlyList<ExcelRichTextRun> runs)
        {
            _hasRichText = true;
            int idx = _entries.Count;
            _entries.Add(runs);
            return idx;
        }

        public List<string> ToPlainStringList()
        {
            var list = new List<string>(_entries.Count);
            for (int i = 0; i < _entries.Count; i++)
            {
                list.Add((string)_entries[i]);
            }
            return list;
        }

        public XDocument BuildXml(XNamespace s)
        {
            var root = new XElement(s + "sst",
                new XAttribute("count", _entries.Count.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("uniqueCount", _entries.Count.ToString(CultureInfo.InvariantCulture)));

            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i] is string plain)
                {
                    var t = new XElement(s + "t");
                    Templates.TemplateXmlHelpers.SetTextPreservingWhitespace(t, plain);
                    root.Add(new XElement(s + "si", t));
                }
                else if (_entries[i] is IReadOnlyList<ExcelRichTextRun> runs)
                {
                    var si = new XElement(s + "si");
                    SpreadsheetCommentsXmlWriter.AppendRichTextRuns(si, runs, s);
                    root.Add(si);
                }
            }

            return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
        }
    }

    private static bool WorksheetRequiresRichPackage(WorksheetBuilder ws)
    {
        if (ws.HasRichOoxmlFeatures ||
            ws.HasExtendedOoxmlFeatures ||
            ws.HasAdvancedPartsFeatures ||
            ws.PageSetupConfig.HasExtendedPrintOptions ||
            ws.Images.Count > 0 ||
            ws.Charts.Count > 0 ||
            ws.PivotTables.Count > 0 ||
            ws.ExcelTables.Count > 0 ||
            ws.Hyperlinks.Count > 0 ||
            ws.ConditionalFormattings.Count > 0 ||
            ws.DataValidations.Count > 0 ||
            ws.BackgroundImageOptions is not null ||
            ws.WatermarkOptions is not null)
        {
            return true;
        }

        if (!ws.CanUseCompactCells)
        {
            foreach (SpreadsheetCellBuilder cell in ws.Cells.Values)
            {
                if (cell.ValueKind == SpreadsheetCellValueKind.RichText ||
                    cell.RichValueMetadataIndex.HasValue)
                {
                    return true;
                }

                if (cell.ValueKind == SpreadsheetCellValueKind.Formula &&
                    (cell.IsDynamicArrayFormula ||
                     ExcelFormulaXmlCompatibility.IsDynamicArrayFormula(cell.FormulaText) ||
                     (cell.FormulaText is not null && cell.FormulaText.Contains('{', StringComparison.Ordinal))))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static XElement BuildRichSheetViews(WorksheetBuilder ws, bool isFirstSheet)
    {
        var sheetView = new XElement(S + "sheetView",
            new XAttribute("workbookViewId", "0"));
        if (!ws.ShowGridLinesValue) sheetView.Add(new XAttribute("showGridLines", "0"));
        if (ws.RightToLeftValue) sheetView.Add(new XAttribute("rightToLeft", "1"));
        if (ws.ZoomScaleValue.HasValue) sheetView.Add(new XAttribute("zoomScale", ws.ZoomScaleValue.Value.ToString(CultureInfo.InvariantCulture)));
        if (isFirstSheet) sheetView.Add(new XAttribute("tabSelected", "1"));

        if (ws.FrozenRows > 0 || ws.FrozenCols > 0)
        {
            string topLeft = SpreadsheetReferenceHelper.ToCellRef(ws.FrozenRows + 1, ws.FrozenCols + 1);
            string activePane = (ws.FrozenRows > 0 && ws.FrozenCols > 0)
                ? "bottomRight"
                : (ws.FrozenRows > 0 ? "bottomLeft" : "topRight");

            var pane = new XElement(S + "pane");
            if (ws.FrozenCols > 0) pane.Add(new XAttribute("xSplit", ws.FrozenCols.ToString(CultureInfo.InvariantCulture)));
            if (ws.FrozenRows > 0) pane.Add(new XAttribute("ySplit", ws.FrozenRows.ToString(CultureInfo.InvariantCulture)));
            pane.Add(new XAttribute("topLeftCell", topLeft));
            pane.Add(new XAttribute("activePane", activePane));
            pane.Add(new XAttribute("state", "frozen"));

            sheetView.Add(pane);
            sheetView.Add(new XElement(S + "selection",
                new XAttribute("pane", activePane),
                new XAttribute("activeCell", topLeft),
                new XAttribute("sqref", topLeft)));
        }
        else if (ws.SplitPaneConfig is { } split)
        {
            var pane = new XElement(S + "pane");
            if (split.XSplitTwips > 0.0) pane.Add(new XAttribute("xSplit", split.XSplitTwips.ToString("G", CultureInfo.InvariantCulture)));
            if (split.YSplitTwips > 0.0) pane.Add(new XAttribute("ySplit", split.YSplitTwips.ToString("G", CultureInfo.InvariantCulture)));
            pane.Add(new XAttribute("topLeftCell", split.TopLeftCell));
            pane.Add(new XAttribute("activePane", split.ActivePane));
            pane.Add(new XAttribute("state", "split"));

            sheetView.Add(pane);
            sheetView.Add(new XElement(S + "selection",
                new XAttribute("pane", split.ActivePane),
                new XAttribute("activeCell", split.TopLeftCell),
                new XAttribute("sqref", split.TopLeftCell)));
        }

        return new XElement(S + "sheetViews", sheetView);
    }

    private static XElement? BuildRichColsElement(WorksheetBuilder ws)
    {
        List<(int Col, double Width)>? widths = ComputeResolvedColumnWidths(ws);
        bool hasColExtras = ws.HiddenColumnsSet.Count > 0 ||
                            ws.ColumnOutlineLevelsMap.Count > 0 ||
                            ws.CollapsedColumnsSet.Count > 0;
        if ((widths is null || widths.Count == 0) && !hasColExtras)
        {
            return null;
        }

        var widthMap = new Dictionary<int, double>();
        var allCols = new SortedSet<int>();
        if (widths is not null)
        {
            for (int i = 0; i < widths.Count; i++)
            {
                widthMap[widths[i].Col] = widths[i].Width;
                allCols.Add(widths[i].Col);
            }
        }

        foreach (int c in ws.HiddenColumnsSet) allCols.Add(c);
        foreach (int c in ws.ColumnOutlineLevelsMap.Keys) allCols.Add(c);
        foreach (int c in ws.CollapsedColumnsSet) allCols.Add(c);

        if (allCols.Count == 0)
        {
            return null;
        }

        var cols = new XElement(S + "cols");
        foreach (int colIndex in allCols)
        {
            string idx = colIndex.ToString(CultureInfo.InvariantCulture);
            var colEl = new XElement(S + "col",
                new XAttribute("min", idx),
                new XAttribute("max", idx));

            if (widthMap.TryGetValue(colIndex, out double width))
            {
                colEl.Add(new XAttribute("width", width.ToString("G", CultureInfo.InvariantCulture)));
                colEl.Add(new XAttribute("customWidth", "1"));
            }
            else
            {
                colEl.Add(new XAttribute("width", "10.71"));
            }

            if (ws.HiddenColumnsSet.Contains(colIndex))
            {
                colEl.Add(new XAttribute("hidden", "1"));
            }

            if (ws.ColumnOutlineLevelsMap.TryGetValue(colIndex, out int lvl) && lvl > 0)
            {
                colEl.Add(new XAttribute("outlineLevel", lvl.ToString(CultureInfo.InvariantCulture)));
            }

            if (ws.CollapsedColumnsSet.Contains(colIndex))
            {
                colEl.Add(new XAttribute("collapsed", "1"));
            }

            cols.Add(colEl);
        }

        return cols;
    }

    private static XElement? BuildPrintOptionsElement(SpreadsheetPageSetup ps)
    {
        if (!ps.PrintGridLinesValue && !ps.PrintHeadingsValue &&
            !ps.HorizontalCenteredValue && !ps.VerticalCenteredValue)
        {
            return null;
        }

        var el = new XElement(S + "printOptions");
        if (ps.HorizontalCenteredValue) el.Add(new XAttribute("horizontalCentered", "1"));
        if (ps.VerticalCenteredValue) el.Add(new XAttribute("verticalCentered", "1"));
        if (ps.PrintHeadingsValue) el.Add(new XAttribute("headings", "1"));
        if (ps.PrintGridLinesValue) el.Add(new XAttribute("gridLines", "1"));
        return el;
    }

    private static XElement? BuildBreaksElement(string localName, SortedSet<int> indices, int maxCoord)
    {
        if (indices.Count == 0) return null;
        string countStr = indices.Count.ToString(CultureInfo.InvariantCulture);
        var container = new XElement(S + localName,
            new XAttribute("count", countStr),
            new XAttribute("manualBreakCount", countStr));
        foreach (int idx in indices)
        {
            container.Add(new XElement(S + "brk",
                new XAttribute("id", idx.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("max", maxCoord.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("man", "1")));
        }
        return container;
    }

    private static void AppendPrintDefinedNames(WorkbookBuilder workbook, XElement definedNames)
    {
        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            WorksheetBuilder ws = workbook.Sheets[i];
            string sheetPrefix = A1Notation.FormatSheetPrefix(ws.Name);

            if (!string.IsNullOrWhiteSpace(ws.PrintAreaRange))
            {
                definedNames.Add(new XElement(S + "definedName",
                    new XAttribute("name", "_xlnm.Print_Area"),
                    new XAttribute("localSheetId", i.ToString(CultureInfo.InvariantCulture)),
                    $"{sheetPrefix}{ws.PrintAreaRange}"));
            }

            if (!string.IsNullOrWhiteSpace(ws.PrintTitleRows) || !string.IsNullOrWhiteSpace(ws.PrintTitleColumns))
            {
                string titleExpr;
                if (!string.IsNullOrWhiteSpace(ws.PrintTitleColumns) && !string.IsNullOrWhiteSpace(ws.PrintTitleRows))
                {
                    titleExpr = $"{sheetPrefix}{ws.PrintTitleColumns},{sheetPrefix}{ws.PrintTitleRows}";
                }
                else if (!string.IsNullOrWhiteSpace(ws.PrintTitleColumns))
                {
                    titleExpr = $"{sheetPrefix}{ws.PrintTitleColumns}";
                }
                else
                {
                    titleExpr = $"{sheetPrefix}{ws.PrintTitleRows}";
                }

                definedNames.Add(new XElement(S + "definedName",
                    new XAttribute("name", "_xlnm.Print_Titles"),
                    new XAttribute("localSheetId", i.ToString(CultureInfo.InvariantCulture)),
                    titleExpr));
            }
        }
    }

    private static bool HasAnyPrintDefinedNames(WorkbookBuilder workbook)
    {
        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            WorksheetBuilder ws = workbook.Sheets[i];
            if (!string.IsNullOrWhiteSpace(ws.PrintAreaRange) ||
                !string.IsNullOrWhiteSpace(ws.PrintTitleRows) ||
                !string.IsNullOrWhiteSpace(ws.PrintTitleColumns))
            {
                return true;
            }
        }
        return false;
    }

    private static string? EmitSheetCommentsAndReturnLegacyDrawingRid(
        WorksheetBuilder ws,
        OpcPackageWriter pkg,
        string sheetPart,
        ref int commentCounter,
        ref int vmlCounter,
        ref int threadedCommentCounter,
        Dictionary<string, (string Id, string DisplayName, string UserId)> workbookPersons)
    {
        string? legacyDrawingRid = null;
        if (ws.LegacyComments.Count > 0)
        {
            commentCounter++;
            string commentPart = $"xl/comments{commentCounter.ToString(CultureInfo.InvariantCulture)}.xml";
            XDocument commentsDoc = SpreadsheetCommentsXmlWriter.BuildLegacyCommentsXml(ws.LegacyComments, S);
            pkg.AddXmlPart(commentPart, commentsDoc, SpreadsheetCommentsXmlWriter.CtComments);
            pkg.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelComments, $"../comments{commentCounter.ToString(CultureInfo.InvariantCulture)}.xml");

            vmlCounter++;
            string vmlPart = $"xl/drawings/vmlDrawing{vmlCounter.ToString(CultureInfo.InvariantCulture)}.vml";
            byte[] vmlBytes = SpreadsheetCommentsXmlWriter.SerializeVmlUtf8(
                SpreadsheetCommentsXmlWriter.BuildVmlDrawingXml(ws.LegacyComments, vmlCounter));
            pkg.AddBinaryPart(vmlPart, vmlBytes, "vml", SpreadsheetCommentsXmlWriter.CtVmlDrawing);
            legacyDrawingRid = pkg.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelVmlDrawing, $"../drawings/vmlDrawing{vmlCounter.ToString(CultureInfo.InvariantCulture)}.vml");
        }

        if (ws.ThreadedComments.Count > 0)
        {
            threadedCommentCounter++;
            string tcPart = $"xl/threadedComments/threadedComment{threadedCommentCounter.ToString(CultureInfo.InvariantCulture)}.xml";
            XDocument tcDoc = SpreadsheetCommentsXmlWriter.BuildThreadedCommentsXml(ws.ThreadedComments);
            pkg.AddXmlPart(tcPart, tcDoc, SpreadsheetCommentsXmlWriter.CtThreadedComments);
            pkg.AddRelationship(sheetPart, SpreadsheetCommentsXmlWriter.RelThreadedComments, $"../threadedComments/threadedComment{threadedCommentCounter.ToString(CultureInfo.InvariantCulture)}.xml");

            for (int i = 0; i < ws.CommentPersons.Count; i++)
            {
                var p = ws.CommentPersons[i];
                workbookPersons.TryAdd(p.Id, p);
            }
        }

        return legacyDrawingRid;
    }

    private static void ApplyRichRowAttributes(WorksheetBuilder ws, int rowNum, XElement rowElem)
    {
        if (ws.HiddenRowsSet.Contains(rowNum))
        {
            rowElem.Add(new XAttribute("hidden", "1"));
        }

        if (ws.RowOutlineLevelsMap.TryGetValue(rowNum, out int lvl) && lvl > 0)
        {
            rowElem.Add(new XAttribute("outlineLevel", lvl.ToString(CultureInfo.InvariantCulture)));
        }

        if (ws.CollapsedRowsSet.Contains(rowNum))
        {
            rowElem.Add(new XAttribute("collapsed", "1"));
        }
    }
}
