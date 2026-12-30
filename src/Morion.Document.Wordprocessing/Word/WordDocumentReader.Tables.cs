using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Word;

public static partial class WordDocumentReader
{
    private static WordReadTable ParseTable(
        XElement tblEl,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        List<WordReadBookmark>? bookmarks,
        List<WordReadTrackedChange>? trackedChanges,
        WordReadContext? readCtx = null)
    {
        string? tblStyleId = null;
        int? tblWidthTwips = null;
        string? tblShading = null;
        WordReadBorders? tblBorders = null;
        bool isFloating = false;
        TextAlignment? tblAlign = null;
        bool isBidiVisual = false;
        int? cellSpacingTwips = null;
        int? tblIndentTwips = null;
        string? tblCaption = null;
        string? tblDescription = null;
        string? tblLookHex = null;

        XElement? tblPr = tblEl.Elements().FirstOrDefault(e => e.Name.LocalName == "tblPr");
        if (tblPr is not null)
        {
            foreach (XElement prop in tblPr.Elements())
            {
                switch (prop.Name.LocalName)
                {
                    case "tblStyle": tblStyleId = GetLocalAttr(prop, "val"); break;
                    case "tblpPr": isFloating = true; break;
                    case "bidiVisual": isBidiVisual = IsToggleEnabled(prop); break;
                    case "jc": tblAlign = ParseAlignment(GetLocalAttr(prop, "val")); break;
                    case "tblCellSpacing":
                        if (!string.Equals(GetLocalAttr(prop, "type"), "pct", StringComparison.OrdinalIgnoreCase))
                        {
                            cellSpacingTwips = TryParseInt(GetLocalAttr(prop, "w"));
                        }
                        break;
                    case "tblInd":
                        if (!string.Equals(GetLocalAttr(prop, "type"), "pct", StringComparison.OrdinalIgnoreCase))
                        {
                            tblIndentTwips = TryParseInt(GetLocalAttr(prop, "w"));
                        }
                        break;
                    case "tblCaption": tblCaption = GetLocalAttr(prop, "val"); break;
                    case "tblDescription": tblDescription = GetLocalAttr(prop, "val"); break;
                    case "tblLook": tblLookHex = GetLocalAttr(prop, "val"); break;
                    case "tblW":
                        if (!string.Equals(GetLocalAttr(prop, "type"), "pct", StringComparison.OrdinalIgnoreCase))
                        {
                            tblWidthTwips = TryParseInt(GetLocalAttr(prop, "w"));
                        }
                        break;
                    case "shd": tblShading = ParseShadingFillHex(prop); break;
                    case "tblBorders": tblBorders = ParseBordersElement(prop); break;
                }
            }
        }

        List<int>? gridWidths = null;
        XElement? tblGrid = tblEl.Elements().FirstOrDefault(e => e.Name.LocalName == "tblGrid");
        if (tblGrid is not null)
        {
            foreach (XElement col in tblGrid.Elements())
            {
                if (col.Name.LocalName == "gridCol" && TryParseInt(GetLocalAttr(col, "w")) is { } cw)
                {
                    (gridWidths ??= new List<int>()).Add(cw);
                }
            }
        }

        var rows = new List<WordReadTableRow>();
        foreach (XElement trEl in tblEl.Elements())
        {
            if (trEl.Name.LocalName != "tr") continue;

            bool isHeader = false;
            int? heightTwips = null;
            string? heightRule = null;
            XElement? trPr = trEl.Elements().FirstOrDefault(e => e.Name.LocalName == "trPr");
            if (trPr is not null)
            {
                XElement? tblHeader = trPr.Elements().FirstOrDefault(e => e.Name.LocalName == "tblHeader");
                if (tblHeader is not null) isHeader = IsToggleEnabled(tblHeader);
                XElement? trHeight = trPr.Elements().FirstOrDefault(e => e.Name.LocalName == "trHeight");
                if (trHeight is not null)
                {
                    heightTwips = TryParseInt(GetLocalAttr(trHeight, "val"));
                    heightRule = GetLocalAttr(trHeight, "hRule");
                }
            }

            var cells = new List<WordReadTableCell>();
            foreach (XElement tcEl in trEl.Elements())
            {
                if (tcEl.Name.LocalName != "tc") continue;
                cells.Add(ParseTableCell(tcEl, rels, styleHeadingLevels, bookmarks, trackedChanges, readCtx));
            }

            rows.Add(new WordReadTableRow(cells, isHeader, heightTwips, heightRule));
        }

        return new WordReadTable(
            rows, tblStyleId, tblWidthTwips, gridWidths, tblShading, tblBorders, isFloating,
            tblAlign, isBidiVisual, cellSpacingTwips, tblIndentTwips, tblCaption, tblDescription, tblLookHex);
    }

    private static WordReadTableCell ParseTableCell(
        XElement tcEl,
        Dictionary<string, RelEntry> rels,
        Dictionary<string, int> styleHeadingLevels,
        List<WordReadBookmark>? bookmarks,
        List<WordReadTrackedChange>? trackedChanges,
        WordReadContext? readCtx = null)
    {
        int gridSpan = 1;
        WordVerticalMergeKind vMerge = WordVerticalMergeKind.None;
        int? widthTwips = null;
        string? shadingHex = null;
        VerticalAlignment? vAlign = null;
        WordReadBorders? borders = null;
        bool fitText = false;
        bool noWrap = false;
        string? textDirection = null;

        XElement? tcPr = tcEl.Elements().FirstOrDefault(e => e.Name.LocalName == "tcPr");
        if (tcPr is not null)
        {
            foreach (XElement prop in tcPr.Elements())
            {
                switch (prop.Name.LocalName)
                {
                    case "tcW":
                        if (!string.Equals(GetLocalAttr(prop, "type"), "pct", StringComparison.OrdinalIgnoreCase))
                        {
                            widthTwips = TryParseInt(GetLocalAttr(prop, "w"));
                        }
                        break;
                    case "gridSpan":
                        if (int.TryParse(GetLocalAttr(prop, "val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int gs) && gs > 1)
                        {
                            gridSpan = gs;
                        }
                        break;
                    case "vMerge":
                        string? vmVal = GetLocalAttr(prop, "val");
                        vMerge = string.Equals(vmVal, "restart", StringComparison.OrdinalIgnoreCase)
                            ? WordVerticalMergeKind.Restart
                            : WordVerticalMergeKind.Continue;
                        break;
                    case "shd":
                        shadingHex = ParseShadingFillHex(prop);
                        break;
                    case "tcBorders":
                        borders = ParseBordersElement(prop);
                        break;
                    case "noWrap":
                        noWrap = IsToggleEnabled(prop);
                        break;
                    case "tcFitText":
                        fitText = IsToggleEnabled(prop);
                        break;
                    case "textDirection":
                        textDirection = GetLocalAttr(prop, "val");
                        break;
                    case "vAlign":
                        string? vaVal = GetLocalAttr(prop, "val");
                        if (string.Equals(vaVal, "center", StringComparison.OrdinalIgnoreCase)) vAlign = VerticalAlignment.Middle;
                        else if (string.Equals(vaVal, "bottom", StringComparison.OrdinalIgnoreCase)) vAlign = VerticalAlignment.Bottom;
                        else if (string.Equals(vaVal, "top", StringComparison.OrdinalIgnoreCase)) vAlign = VerticalAlignment.Top;
                        break;
                }
            }
        }

        var paragraphs = new List<WordReadParagraph>();
        var nestedTables = new List<WordReadTable>();
        ParseContainerChildren(tcEl, rels, styleHeadingLevels, paragraphs, nestedTables, bookmarks, trackedChanges, readCtx);

        string cellText;
        if (paragraphs.Count == 0)
        {
            cellText = string.Empty;
        }
        else if (paragraphs.Count == 1)
        {
            cellText = paragraphs[0].Text;
        }
        else
        {
            var sb = new StringBuilder();
            for (int i = 0; i < paragraphs.Count; i++)
            {
                if (i > 0) sb.Append('\n');
                sb.Append(paragraphs[i].Text);
            }

            cellText = sb.ToString();
        }

        return new WordReadTableCell(cellText, paragraphs, gridSpan, vMerge, nestedTables, widthTwips, shadingHex, vAlign, borders, fitText, noWrap, textDirection);
    }
}
