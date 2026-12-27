using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;

namespace Morion.Document;

/// <summary>
/// Pure-managed, NativeAOT-safe ECMA-376 structural schema rule validator verifying child element ordering
/// and attribute value ranges across WordprocessingML, SpreadsheetML, PresentationML, and DrawingML Charts
/// with zero reflection and zero XSD runtime dependencies.
/// </summary>
internal static class OoxmlSchemaRulesValidator
{
    private const string WordMainNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string SpreadsheetMainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string PresentationMainNs = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private const string ChartMainNs = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly FrozenDictionary<string, int> WordPPrOrder = CreateOrderMap(
        "pStyle", "keepNext", "keepLines", "pageBreakBefore", "framePr", "widowControl",
        "numPr", "suppressLineNumbers", "pBdr", "shd", "tabs", "suppressAutoHyphens",
        "kinsoku", "wordWrap", "overflowPunct", "topLinePunct", "autoSpaceDE", "autoSpaceDN",
        "bidi", "adjustRightInd", "snapToGrid", "spacing", "ind", "contextualSpacing",
        "mirrorIndents", "suppressOverlap", "jc", "textDirection", "textAlignment",
        "textboxTightWrap", "outlineLvl", "divId", "cnfStyle", "rPr", "sectPr", "pPrChange");

    private static readonly FrozenDictionary<string, int> WordRPrOrder = CreateOrderMap(
        "ins", "del", "moveFrom", "moveTo",
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike",
        "outline", "shadow", "emboss", "imprint", "noProof", "snapToGrid", "vanish", "webHidden",
        "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u", "effect",
        "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout",
        "specVanish", "oMath", "rPrChange");

    private static readonly FrozenDictionary<string, int> WordTblPrOrder = CreateOrderMap(
        "tblStyle", "tblpPr", "tblOverlap", "bidiVisual", "tblStyleRowBandSize", "tblStyleColBandSize",
        "tblW", "jc", "tblCellSpacing", "tblInd", "tblBorders", "shd", "tblLayout", "tblCellMar",
        "tblLook", "tblCaption", "tblDescription", "tblPrChange");

    private static readonly FrozenDictionary<string, int> WordSectPrOrder = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["headerReference"] = 0, ["footerReference"] = 0, ["footnotePr"] = 1, ["endnotePr"] = 2,
        ["type"] = 3, ["pgSz"] = 4, ["pgMar"] = 5, ["paperSrc"] = 6, ["pgBorders"] = 7,
        ["lnNumType"] = 8, ["pgNumType"] = 9, ["cols"] = 10, ["formProt"] = 11, ["vAlign"] = 12,
        ["noEndnote"] = 13, ["titlePg"] = 14, ["textDirection"] = 15, ["bidi"] = 16,
        ["rtlGutter"] = 17, ["docGrid"] = 18, ["printerSettings"] = 19, ["sectPrChange"] = 20
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, int> WordTblChildOrder = CreateOrderMap("tblPr", "tblGrid", "tr");

    private static readonly FrozenDictionary<string, int> WorkbookOrder = CreateOrderMap(
        "fileVersion", "fileSharing", "workbookPr", "workbookProtection", "bookViews", "sheets",
        "functionGroups", "externalReferences", "definedNames", "calcPr", "oleSize",
        "customWorkbookViews", "pivotCaches", "smartTagPr", "smartTagTypes", "webPublishing",
        "fileRecoveryPr", "webPublishObjects", "extLst");

    private static readonly FrozenDictionary<string, int> WorksheetOrder = CreateOrderMap(
        "sheetPr", "dimension", "sheetViews", "sheetFormatPr", "cols", "sheetData",
        "sheetCalcPr", "sheetProtection", "protectedRanges", "scenarios", "autoFilter",
        "sortState", "dataConsolidate", "customSheetViews", "mergeCells", "phoneticPr",
        "conditionalFormatting", "dataValidations", "hyperlinks", "printOptions", "pageMargins",
        "pageSetup", "headerFooter", "rowBreaks", "colBreaks", "customProperties", "cellWatches",
        "ignoredErrors", "smartTags", "drawing", "legacyDrawing", "legacyDrawingHF", "drawingHF",
        "picture", "oleObjects", "controls", "webPublishItems", "tableParts", "extLst");

    private static readonly FrozenDictionary<string, int> PresentationOrder = CreateOrderMap(
        "sldMasterIdLst", "notesMasterIdLst", "handoutMasterIdLst", "sldIdLst", "sldSz", "notesSz",
        "smartTags", "embeddedFontLst", "custShowLst", "photoAlbum", "custDataLst", "kinsoku",
        "defaultTextStyle", "modifyVerifier", "extLst");

    private static readonly FrozenDictionary<string, int> SlideOrder = CreateOrderMap(
        "cSld", "clrMapOvr", "transition", "timing", "extLst");

    private static readonly FrozenDictionary<string, int> CommonSlideDataOrder = CreateOrderMap(
        "bg", "spTree", "custDataLst", "controls", "extLst");

    private static readonly FrozenDictionary<string, int> GroupShapeOrder = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["nvGrpSpPr"] = 0, ["grpSpPr"] = 1, ["sp"] = 2, ["grpSp"] = 2,
        ["graphicFrame"] = 2, ["cxnSp"] = 2, ["pic"] = 2, ["contentPart"] = 2, ["extLst"] = 3
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, int> ChartSpaceOrder = CreateOrderMap(
        "date1904", "lang", "roundedCorners", "style", "clrMapOvr", "pivotSource", "protection",
        "chart", "spPr", "txPr", "externalData", "printSettings", "userShapes", "extLst");

    private static readonly FrozenDictionary<string, int> ChartOrder = CreateOrderMap(
        "title", "autoTitleDeleted", "pivotFmts", "view3D", "floor", "sideWall", "backWall",
        "plotArea", "legend", "plotVisOnly", "dispBlanksAs", "showDLblsOverMax", "extLst");

    /// <summary>Validates WordprocessingML element ordering and attribute ranges across Word XML parts.</summary>
    public static void ValidateWord(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (!kvp.Key.StartsWith("word/", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
            {
                continue;
            }

            string part = kvp.Key;
            foreach (XElement el in kvp.Value.Root.DescendantsAndSelf())
            {
                string local = el.Name.LocalName;
                if (string.Equals(el.Name.NamespaceName, WordMainNs, StringComparison.Ordinal))
                {
                    switch (local)
                    {
                        case "pPr":
                            ValidateChildOrder(el, WordPPrOrder, part, "DOCX_SCHEMA_ORDER_PPR", "w:pPr", issues, WordMainNs);
                            ValidateWordOutlineLevel(el, part, issues);
                            break;
                        case "rPr":
                            ValidateChildOrder(el, WordRPrOrder, part, "DOCX_SCHEMA_ORDER_RPR", "w:rPr", issues, WordMainNs);
                            ValidateWordPositiveIntChildAttr(el, "sz", part, issues);
                            ValidateWordPositiveIntChildAttr(el, "szCs", part, issues);
                            break;
                        case "tblPr":
                            ValidateChildOrder(el, WordTblPrOrder, part, "DOCX_SCHEMA_ORDER_TBLPR", "w:tblPr", issues, WordMainNs);
                            break;
                        case "sectPr":
                            ValidateChildOrder(el, WordSectPrOrder, part, "DOCX_SCHEMA_ORDER_SECTPR", "w:sectPr", issues, WordMainNs);
                            ValidateWordPageSize(el, part, issues);
                            break;
                        case "tbl":
                            ValidateChildOrder(el, WordTblChildOrder, part, "DOCX_SCHEMA_ORDER_TBL", "w:tbl", issues, WordMainNs);
                            break;
                        case "gridSpan":
                            ValidateWordMinIntAttr(el, "val", 1, part, "DOCX_INVALID_ATTR_RANGE", "w:gridSpan/@w:val", issues);
                            break;
                    }
                }
                else if (local is "extent" or "ext")
                {
                    ValidateNonNegativeExtent(el, part, issues);
                }
            }
        }
    }

    /// <summary>Validates SpreadsheetML workbook/worksheet ordering, sheetId uniqueness, and A1 cell/range syntax.</summary>
    public static void ValidateSpreadsheet(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        if (xmlDocs.TryGetValue("xl/workbook.xml", out XDocument? wb) && wb.Root is not null)
        {
            ValidateChildOrder(wb.Root, WorkbookOrder, "xl/workbook.xml", "XLSX_SCHEMA_ORDER_WORKBOOK", "workbook", issues, SpreadsheetMainNs);

            var seenSheetIds = new HashSet<uint>();
            foreach (XElement sheet in wb.Root.Descendants().Where(e => e.Name.LocalName == "sheet"))
            {
                string? sheetIdRaw = (string?)sheet.Attribute("sheetId");
                if (!uint.TryParse(sheetIdRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint sheetId) || sheetId == 0)
                {
                    AddError(issues, "xl/workbook.xml", "XLSX_INVALID_SHEET_ID",
                        $"Workbook <sheet> attribute sheetId '{sheetIdRaw}' must be an integer > 0.");
                }
                else if (!seenSheetIds.Add(sheetId))
                {
                    AddError(issues, "xl/workbook.xml", "XLSX_DUPLICATE_SHEET_ID",
                        $"Workbook <sheet> contains duplicate sheetId '{sheetId.ToString(CultureInfo.InvariantCulture)}'.");
                }

                if (string.IsNullOrWhiteSpace((string?)sheet.Attribute("name")))
                {
                    AddError(issues, "xl/workbook.xml", "XLSX_EMPTY_SHEET_NAME",
                        "Workbook <sheet> must specify a non-empty name attribute.");
                }
            }
        }

        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (kvp.Value.Root is null || !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) continue;
            if (kvp.Value.Root.Name.LocalName == "worksheet")
                ValidateWorksheetPart(kvp.Key, kvp.Value.Root, issues);
            else if (kvp.Key.StartsWith("xl/drawings/drawing", StringComparison.OrdinalIgnoreCase))
                foreach (XElement el in kvp.Value.Root.Descendants().Where(e => e.Name.LocalName == "ext"))
                    ValidateNonNegativeExtent(el, kvp.Key, issues);
        }
    }

    /// <summary>Validates PresentationML presentation ordering, unique slide IDs, slide/group shape ordering, and non-negative extents.</summary>
    public static void ValidatePresentation(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        if (xmlDocs.TryGetValue("ppt/presentation.xml", out XDocument? pres) && pres.Root is not null)
        {
            ValidateChildOrder(pres.Root, PresentationOrder, "ppt/presentation.xml", "PPTX_SCHEMA_ORDER_PRESENTATION", "p:presentation", issues, PresentationMainNs);

            var seenSlideIds = new HashSet<uint>();
            foreach (XElement sldId in pres.Root.Descendants().Where(e => e.Name.LocalName == "sldId"))
            {
                string? idRaw = (string?)sldId.Attribute("id");
                if (uint.TryParse(idRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint idVal) &&
                    idVal >= 256 && !seenSlideIds.Add(idVal))
                    AddError(issues, "ppt/presentation.xml", "PPTX_DUPLICATE_SLIDE_ID",
                        $"Duplicate slide id '{idVal.ToString(CultureInfo.InvariantCulture)}' in <p:sldIdLst>.");

                string? rid = (string?)sldId.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName == RelNs);
                if (string.IsNullOrWhiteSpace(rid))
                    AddError(issues, "ppt/presentation.xml", "PPTX_MISSING_SLIDE_REL_ID",
                        $"Slide entry <p:sldId id=\"{idRaw}\"> is missing required r:id relationship attribute.");
            }

            ValidatePositivePresentationSize(pres.Root, "sldSz", issues);
            ValidatePositivePresentationSize(pres.Root, "notesSz", issues);
        }

        ValidateSlideParts(xmlDocs, issues);
    }

    /// <summary>Validates PresentationML slide parts (<c>p:sld</c>, <c>p:cSld</c>, <c>p:spTree</c>, <c>p:grpSp</c>, and extents).</summary>
    public static void ValidateSlideParts(Dictionary<string, XDocument> xmlDocs, List<OoxmlValidationIssue> issues)
    {
        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (!kvp.Key.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) || kvp.Value.Root is null) continue;

            string part = kvp.Key;
            XElement root = kvp.Value.Root;
            if (root.Name.LocalName == "sld")
                ValidateChildOrder(root, SlideOrder, part, "PPTX_SCHEMA_ORDER_SLIDE", "p:sld", issues, PresentationMainNs);

            XElement? cSld = root.Elements().FirstOrDefault(e => e.Name.LocalName == "cSld");
            if (cSld is null)
            {
                AddError(issues, part, "PPTX_SLIDE_MISSING_CSLD", "Slide <p:sld> is missing required <p:cSld> element.");
            }
            else
            {
                ValidateChildOrder(cSld, CommonSlideDataOrder, part, "PPTX_SCHEMA_ORDER_CSLD", "p:cSld", issues, PresentationMainNs);
                XElement? spTree = cSld.Elements().FirstOrDefault(e => e.Name.LocalName == "spTree");
                if (spTree is null)
                    AddError(issues, part, "PPTX_SLIDE_MISSING_SPTREE", "Slide <p:cSld> is missing required <p:spTree> element.");
                else
                    ValidateGroupShapeContainer(spTree, part, "p:spTree", issues);
            }

            foreach (XElement grpSp in root.Descendants().Where(e => e.Name.LocalName == "grpSp"))
                ValidateGroupShapeContainer(grpSp, part, "p:grpSp", issues);

            foreach (XElement el in root.Descendants().Where(e => e.Name.LocalName is "ext" or "chExt"))
                ValidateNonNegativeExtent(el, part, issues);
        }
    }

    /// <summary>Validates DrawingML chart parts (<c>c:chartSpace</c> and <c>c:chart</c> child ordering and series indices).</summary>
    public static void ValidateCharts(Dictionary<string, XDocument> xmlDocs, string prefix, List<OoxmlValidationIssue> issues)
    {
        foreach (KeyValuePair<string, XDocument> kvp in xmlDocs)
        {
            if (!kvp.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !kvp.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is not { Name.LocalName: "chartSpace" } chartSpace)
            {
                continue;
            }

            string part = kvp.Key;
            ValidateChildOrder(chartSpace, ChartSpaceOrder, part, "CHART_SCHEMA_ORDER_SPACE", "c:chartSpace", issues, ChartMainNs);

            XElement? chart = chartSpace.Elements().FirstOrDefault(e => e.Name.LocalName == "chart");
            if (chart is null)
            {
                AddError(issues, part, "CHART_MISSING_CHART", "Chart <c:chartSpace> is missing required <c:chart> element.");
                continue;
            }

            ValidateChildOrder(chart, ChartOrder, part, "CHART_SCHEMA_ORDER_CHART", "c:chart", issues, ChartMainNs);
            foreach (XElement ser in chart.Descendants().Where(e => e.Name.LocalName == "ser"))
            {
                ValidateNonNegativeChartVal(ser, "idx", part, issues);
                ValidateNonNegativeChartVal(ser, "order", part, issues);
            }
        }
    }

    /// <summary>Validates whether <paramref name="cellRef"/> is a legal Excel A1-style cell address (<c>A1</c>..<c>XFD1048576</c>).</summary>
    internal static bool IsValidA1CellReference(ReadOnlySpan<char> cellRef)
    {
        if (cellRef.Length is < 2 or > 10) return false;

        int i = 0, col = 0;
        while (i < cellRef.Length && cellRef[i] is >= 'A' and <= 'Z')
        {
            col = (col * 26) + (cellRef[i++] - 'A' + 1);
            if (i > 3) return false;
        }

        if (i == 0 || col is < 1 or > 16384 || i >= cellRef.Length || cellRef[i] is < '1' or > '9') return false;

        int row = 0;
        while (i < cellRef.Length)
        {
            char ch = cellRef[i++];
            if (ch is < '0' or > '9') return false;
            row = (row * 10) + (ch - '0');
            if (row > 1_048_576) return false;
        }

        return row is >= 1 and <= 1_048_576;
    }

    /// <summary>Validates whether <paramref name="refOrRange"/> is a legal single A1 cell address or <c>A1:B2</c> range.</summary>
    internal static bool IsValidA1CellRefOrRange(ReadOnlySpan<char> refOrRange)
    {
        int colon = refOrRange.IndexOf(':');
        if (colon < 0) return IsValidA1CellReference(refOrRange);
        return !refOrRange[(colon + 1)..].Contains(':') &&
               IsValidA1CellReference(refOrRange[..colon]) &&
               IsValidA1CellReference(refOrRange[(colon + 1)..]);
    }

    private static void ValidateWorksheetPart(string part, XElement root, List<OoxmlValidationIssue> issues)
    {
        ValidateChildOrder(root, WorksheetOrder, part, "XLSX_SCHEMA_ORDER_WORKSHEET", "worksheet", issues, SpreadsheetMainNs);

        XElement? sheetData = root.Elements().FirstOrDefault(e => e.Name.LocalName == "sheetData");
        if (sheetData is null)
        {
            AddError(issues, part, "XLSX_MISSING_SHEET_DATA", "Worksheet is missing required <sheetData> element.");
        }
        else
        {
            foreach (XElement row in sheetData.Elements().Where(e => e.Name.LocalName == "row"))
            {
                string? rowAttr = (string?)row.Attribute("r");
                if (rowAttr is not null &&
                    (!int.TryParse(rowAttr, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rowIdx) || rowIdx is < 1 or > 1_048_576))
                {
                    AddError(issues, part, "XLSX_INVALID_ROW_INDEX", $"Worksheet <row r=\"{rowAttr}\"> must be between 1 and 1048576.");
                }

                foreach (XElement c in row.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    string? rAttr = (string?)c.Attribute("r");
                    if (rAttr is not null && !IsValidA1CellReference(rAttr.AsSpan()))
                    {
                        AddError(issues, part, "XLSX_INVALID_CELL_REF", $"Worksheet cell reference '{rAttr}' is not a valid A1 address (A1..XFD1048576).");
                    }
                }
            }
        }

        foreach (XElement col in root.Elements().Where(e => e.Name.LocalName == "cols").Elements().Where(e => e.Name.LocalName == "col"))
        {
            string? minRaw = (string?)col.Attribute("min");
            string? maxRaw = (string?)col.Attribute("max");
            if (!int.TryParse(minRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int minCol) ||
                !int.TryParse(maxRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int maxCol) ||
                minCol < 1 || maxCol > 16384 || minCol > maxCol)
            {
                AddError(issues, part, "XLSX_INVALID_COL_RANGE", $"Worksheet <col min=\"{minRaw}\" max=\"{maxRaw}\"> must satisfy 1 <= min <= max <= 16384.");
            }
        }

        foreach (XElement mc in root.Elements().Where(e => e.Name.LocalName == "mergeCells").Elements().Where(e => e.Name.LocalName == "mergeCell"))
        {
            string? refAttr = (string?)mc.Attribute("ref");
            if (string.IsNullOrWhiteSpace(refAttr) || !IsValidA1CellRefOrRange(refAttr.AsSpan()))
            {
                AddError(issues, part, "XLSX_INVALID_CELL_REF", $"Worksheet <mergeCell ref=\"{refAttr}\"> is not a valid A1 range.");
            }
        }
    }

    private static void ValidateGroupShapeContainer(XElement container, string part, string displayName, List<OoxmlValidationIssue> issues)
    {
        ValidateChildOrder(container, GroupShapeOrder, part, "PPTX_SCHEMA_ORDER_SPTREE", displayName, issues, PresentationMainNs);
        if (container.Elements().All(e => e.Name.LocalName != "grpSpPr"))
        {
            AddError(issues, part, "PPTX_SLIDE_MISSING_GRPSPPR", $"<{displayName}> must include <p:grpSpPr>.");
        }
    }

    private static void ValidatePositivePresentationSize(XElement presRoot, string elementLocalName, List<OoxmlValidationIssue> issues)
    {
        XElement? sz = presRoot.Elements().FirstOrDefault(e => e.Name.LocalName == elementLocalName);
        if (sz is null) return;

        string? cxRaw = (string?)sz.Attribute("cx");
        string? cyRaw = (string?)sz.Attribute("cy");
        if (!long.TryParse(cxRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) || cx <= 0 ||
            !long.TryParse(cyRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy) || cy <= 0)
        {
            AddError(issues, "ppt/presentation.xml", "PPTX_INVALID_EXTENT",
                $"<p:{elementLocalName} cx=\"{cxRaw}\" cy=\"{cyRaw}\"> must have positive cx and cy EMU dimensions.");
        }
    }

    private static void ValidateNonNegativeExtent(XElement el, string part, List<OoxmlValidationIssue> issues)
    {
        string? cxRaw = (string?)el.Attribute("cx");
        string? cyRaw = (string?)el.Attribute("cy");
        if (cxRaw is not null && (!long.TryParse(cxRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long cx) || cx < 0))
        {
            AddError(issues, part, "OOXML_NEGATIVE_EXTENT", $"Element <{el.Name.LocalName}> has invalid cx extent '{cxRaw}' (must be >= 0).");
        }

        if (cyRaw is not null && (!long.TryParse(cyRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out long cy) || cy < 0))
        {
            AddError(issues, part, "OOXML_NEGATIVE_EXTENT", $"Element <{el.Name.LocalName}> has invalid cy extent '{cyRaw}' (must be >= 0).");
        }
    }

    private static void ValidateWordOutlineLevel(XElement pPr, string part, List<OoxmlValidationIssue> issues)
    {
        XElement? outline = pPr.Elements().FirstOrDefault(e => e.Name.LocalName == "outlineLvl");
        if (outline is null) return;
        string? val = (string?)outline.Attributes().FirstOrDefault(a => a.Name.LocalName == "val");
        if (!int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int lvl) || lvl is < 0 or > 9)
        {
            AddError(issues, part, "DOCX_INVALID_ATTR_RANGE", $"Word <w:outlineLvl w:val=\"{val}\"> must be between 0 and 9.");
        }
    }

    private static void ValidateWordPageSize(XElement sectPr, string part, List<OoxmlValidationIssue> issues)
    {
        XElement? pgSz = sectPr.Elements().FirstOrDefault(e => e.Name.LocalName == "pgSz");
        if (pgSz is null) return;
        ValidateWordMinIntAttr(pgSz, "w", 1, part, "DOCX_INVALID_ATTR_RANGE", "w:pgSz/@w:w", issues);
        ValidateWordMinIntAttr(pgSz, "h", 1, part, "DOCX_INVALID_ATTR_RANGE", "w:pgSz/@w:h", issues);
    }

    private static void ValidateWordPositiveIntChildAttr(XElement parent, string childLocalName, string part, List<OoxmlValidationIssue> issues)
    {
        XElement? child = parent.Elements().FirstOrDefault(e => e.Name.LocalName == childLocalName);
        if (child is not null) ValidateWordMinIntAttr(child, "val", 1, part, "DOCX_INVALID_ATTR_RANGE", $"w:{childLocalName}/@w:val", issues);
    }

    private static void ValidateWordMinIntAttr(
        XElement el, string attrLocalName, int minInclusive, string part, string code, string label, List<OoxmlValidationIssue> issues)
    {
        string? raw = (string?)el.Attributes().FirstOrDefault(a => a.Name.LocalName == attrLocalName);
        if (raw is not null && (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) || val < minInclusive))
        {
            AddError(issues, part, code, $"Word attribute {label}='{raw}' must be an integer >= {minInclusive.ToString(CultureInfo.InvariantCulture)}.");
        }
    }

    private static void ValidateNonNegativeChartVal(XElement ser, string childLocalName, string part, List<OoxmlValidationIssue> issues)
    {
        XElement? child = ser.Elements().FirstOrDefault(e => e.Name.LocalName == childLocalName);
        if (child is null) return;
        string? raw = (string?)child.Attribute("val");
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int val) || val < 0)
        {
            AddError(issues, part, "CHART_INVALID_SERIES_INDEX", $"Chart <c:ser>/<c:{childLocalName} val=\"{raw}\"> must be an integer >= 0.");
        }
    }

    private static void ValidateChildOrder(
        XElement parent, FrozenDictionary<string, int> orderMap, string part, string code,
        string containerName, List<OoxmlValidationIssue> issues, string expectedNamespace)
    {
        int lastRank = -1;
        string? lastChildName = null;
        foreach (XElement child in parent.Elements())
        {
            if (!string.Equals(child.Name.NamespaceName, expectedNamespace, StringComparison.Ordinal) ||
                !orderMap.TryGetValue(child.Name.LocalName, out int rank))
            {
                continue;
            }

            if (rank < lastRank)
            {
                AddError(issues, part, code, $"<{containerName}> child <{child.Name.LocalName}> appears out of ECMA-376 schema order after <{lastChildName}>.");
            }
            else
            {
                lastRank = rank;
                lastChildName = child.Name.LocalName;
            }
        }
    }

    private static FrozenDictionary<string, int> CreateOrderMap(params ReadOnlySpan<string> orderedNames)
    {
        var map = new Dictionary<string, int>(orderedNames.Length, StringComparer.Ordinal);
        for (int i = 0; i < orderedNames.Length; i++) map[orderedNames[i]] = i;
        return map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static void AddError(List<OoxmlValidationIssue> issues, string part, string code, string message) =>
        issues.Add(new OoxmlValidationIssue(OoxmlValidationSeverity.Error, part, code, message));
}
