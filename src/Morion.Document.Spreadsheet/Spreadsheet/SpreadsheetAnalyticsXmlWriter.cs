using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

internal static class SpreadsheetAnalyticsXmlWriter
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private const string RelHyperlink = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";
    private const string RelTable = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/table";
    private const string ChartUri = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    public static XElement BuildChartAnchor(
        WorksheetChartModel chart,
        OpcPackageWriter pkg,
        string drawingPart,
        ref int chartCounter,
        ref int chartStyleCounter,
        ref int chartColorStyleCounter,
        ref int chartDrawingCounter,
        ref uint shapeId,
        XNamespace xdr,
        XNamespace a,
        XNamespace r)
    {
        string rid = SpreadsheetAdvancedPartsXmlWriter.EmitChartPartWithCompanions(
            chart.Builder, pkg, drawingPart, ref chartCounter,
            ref chartStyleCounter, ref chartColorStyleCounter, ref chartDrawingCounter);

        int fromCol = chart.FromCol1Based - 1;
        int fromRow = chart.FromRow1Based - 1;
        int toCol = chart.ToCol1Based > chart.FromCol1Based ? chart.ToCol1Based - 1 : chart.ToCol1Based;
        int toRow = chart.ToRow1Based > chart.FromRow1Based ? chart.ToRow1Based - 1 : chart.ToRow1Based;
        string idStr = (shapeId++).ToString(CultureInfo.InvariantCulture);

        return new XElement(xdr + "twoCellAnchor",
            new XElement(xdr + "from",
                new XElement(xdr + "col", fromCol.ToString(CultureInfo.InvariantCulture)),
                new XElement(xdr + "colOff", "0"),
                new XElement(xdr + "row", fromRow.ToString(CultureInfo.InvariantCulture)),
                new XElement(xdr + "rowOff", "0")),
            new XElement(xdr + "to",
                new XElement(xdr + "col", toCol.ToString(CultureInfo.InvariantCulture)),
                new XElement(xdr + "colOff", "0"),
                new XElement(xdr + "row", toRow.ToString(CultureInfo.InvariantCulture)),
                new XElement(xdr + "rowOff", "0")),
            new XElement(xdr + "graphicFrame",
                new XAttribute("macro", string.Empty),
                new XElement(xdr + "nvGraphicFramePr",
                    new XElement(xdr + "cNvPr",
                        new XAttribute("id", idStr),
                        new XAttribute("name", $"Chart {chartCounter.ToString(CultureInfo.InvariantCulture)}")),
                    new XElement(xdr + "cNvGraphicFramePr")),
                new XElement(xdr + "xfrm",
                    new XElement(a + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                    new XElement(a + "ext", new XAttribute("cx", "0"), new XAttribute("cy", "0"))),
                new XElement(a + "graphic",
                    new XElement(a + "graphicData",
                        new XAttribute("uri", ChartUri),
                        new XElement(C + "chart",
                            new XAttribute(XNamespace.Xmlns + "c", C.NamespaceName),
                            new XAttribute(r + "id", rid))))),
            new XElement(xdr + "clientData"));
    }

    public static void AppendConditionalFormattings(
        XElement worksheetRoot,
        WorksheetBuilder ws,
        SpreadsheetStylesRegistry styles,
        XNamespace s)
    {
        int priority = 1;
        foreach (ConditionalFormattingRuleGroup group in ws.ConditionalFormattings)
        {
            if (group.Rules.Count == 0)
            {
                continue;
            }

            var cfElem = new XElement(s + "conditionalFormatting",
                new XAttribute("sqref", group.Sqref));

            string topLeftCell = ResolveTopLeftCell(group.Sqref);
            foreach (ConditionalRuleModel rule in group.Rules)
            {
                cfElem.Add(BuildCfRuleElement(rule, priority++, topLeftCell, styles, s));
            }

            worksheetRoot.Add(cfElem);
        }
    }

    private static string ResolveTopLeftCell(string sqref)
    {
        if (A1MultiRange.TryParse(sqref, out A1MultiRange? multi) && multi is { Ranges.Count: > 0 })
        {
            return multi.Ranges[0].Start.ToA1String(includeAbsoluteMarkers: false);
        }
        return "A1";
    }

    private static XElement BuildCfRuleElement(
        ConditionalRuleModel rule,
        int priority,
        string topLeftCell,
        SpreadsheetStylesRegistry styles,
        XNamespace s)
    {
        string typeStr = rule.Kind switch
        {
            ConditionalRuleKind.CellIs => "cellIs",
            ConditionalRuleKind.Expression => "expression",
            ConditionalRuleKind.ColorScale2 or ConditionalRuleKind.ColorScale3 => "colorScale",
            ConditionalRuleKind.DataBar => "dataBar",
            ConditionalRuleKind.IconSet => "iconSet",
            ConditionalRuleKind.Top10 => "top10",
            ConditionalRuleKind.AboveAverage => "aboveAverage",
            ConditionalRuleKind.DuplicateValues => "duplicateValues",
            ConditionalRuleKind.UniqueValues => "uniqueValues",
            ConditionalRuleKind.TimePeriod => "timePeriod",
            ConditionalRuleKind.ContainsBlanks => "containsBlanks",
            ConditionalRuleKind.NotContainsBlanks => "notContainsBlanks",
            ConditionalRuleKind.BeginsWith => "beginsWith",
            ConditionalRuleKind.EndsWith => "endsWith",
            ConditionalRuleKind.ContainsText => "containsText",
            _ => throw new ArgumentOutOfRangeException(nameof(rule))
        };

        var ruleEl = new XElement(s + "cfRule",
            new XAttribute("type", typeStr));

        bool supportsDxf = rule.Kind is not (ConditionalRuleKind.ColorScale2 or ConditionalRuleKind.ColorScale3 or ConditionalRuleKind.DataBar or ConditionalRuleKind.IconSet);
        if (supportsDxf && (!string.IsNullOrEmpty(rule.FillHex) || !string.IsNullOrEmpty(rule.FontColorHex) || rule.Bold))
        {
            int dxfId = styles.RegisterDxf(new DxfStyleDefinition(rule.FillHex, rule.FontColorHex, rule.Bold));
            ruleEl.Add(new XAttribute("dxfId", dxfId.ToString(CultureInfo.InvariantCulture)));
        }

        ruleEl.Add(new XAttribute("priority", priority.ToString(CultureInfo.InvariantCulture)));
        if (rule.StopIfTrue)
        {
            ruleEl.Add(new XAttribute("stopIfTrue", "1"));
        }

        if (rule.Kind == ConditionalRuleKind.CellIs && rule.Operator.HasValue)
        {
            ruleEl.Add(new XAttribute("operator", SpreadsheetAnalyticsHelper.MapOperator(rule.Operator.Value)));
        }

        switch (rule.Kind)
        {
            case ConditionalRuleKind.CellIs:
                ruleEl.Add(new XElement(s + "formula", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(rule.Formula1!)));
                if (rule.Operator is ConditionalOperator.Between or ConditionalOperator.NotBetween && !string.IsNullOrEmpty(rule.Formula2))
                {
                    ruleEl.Add(new XElement(s + "formula", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(rule.Formula2)));
                }
                break;

            case ConditionalRuleKind.Expression:
                ruleEl.Add(new XElement(s + "formula", ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(rule.Formula1!)));
                break;

            case ConditionalRuleKind.ColorScale2:
            {
                var cs = new XElement(s + "colorScale");
                if (rule.CustomCfvos is { Count: 2 } custom)
                {
                    cs.Add(BuildCfvoElement(custom[0], s), BuildCfvoElement(custom[1], s));
                }
                else
                {
                    cs.Add(new XElement(s + "cfvo", new XAttribute("type", "min")), new XElement(s + "cfvo", new XAttribute("type", "max")));
                }
                cs.Add(
                    new XElement(s + "color", new XAttribute("rgb", rule.MinColorHex!)),
                    new XElement(s + "color", new XAttribute("rgb", rule.MaxColorHex!)));
                ruleEl.Add(cs);
                break;
            }

            case ConditionalRuleKind.ColorScale3:
            {
                var cs = new XElement(s + "colorScale");
                if (rule.CustomCfvos is { Count: 3 } custom)
                {
                    cs.Add(BuildCfvoElement(custom[0], s), BuildCfvoElement(custom[1], s), BuildCfvoElement(custom[2], s));
                }
                else
                {
                    cs.Add(
                        new XElement(s + "cfvo", new XAttribute("type", "min")),
                        new XElement(s + "cfvo", new XAttribute("type", "percentile"), new XAttribute("val", "50")),
                        new XElement(s + "cfvo", new XAttribute("type", "max")));
                }
                cs.Add(
                    new XElement(s + "color", new XAttribute("rgb", rule.MinColorHex!)),
                    new XElement(s + "color", new XAttribute("rgb", rule.MidColorHex!)),
                    new XElement(s + "color", new XAttribute("rgb", rule.MaxColorHex!)));
                ruleEl.Add(cs);
                break;
            }

            case ConditionalRuleKind.DataBar:
            {
                var db = new XElement(s + "dataBar");
                if (!rule.ShowValue) db.Add(new XAttribute("showValue", "0"));
                if (rule.CustomCfvos is { Count: 2 } custom)
                {
                    db.Add(BuildCfvoElement(custom[0], s), BuildCfvoElement(custom[1], s));
                }
                else
                {
                    db.Add(new XElement(s + "cfvo", new XAttribute("type", "min")), new XElement(s + "cfvo", new XAttribute("type", "max")));
                }
                db.Add(new XElement(s + "color", new XAttribute("rgb", rule.MinColorHex!)));
                ruleEl.Add(db);
                break;
            }

            case ConditionalRuleKind.IconSet:
            {
                string iconName = SpreadsheetX14XmlWriter.MapIconSetType(rule.IconSetType ?? ExcelIconSetType.ThreeTrafficLights1);
                var iconEl = new XElement(s + "iconSet", new XAttribute("iconSet", iconName));
                if (!rule.ShowValue) iconEl.Add(new XAttribute("showValue", "0"));
                if (rule.Reverse) iconEl.Add(new XAttribute("reverse", "1"));
                IReadOnlyList<ExcelCfvo> thresholds = rule.CustomCfvos is { Count: >= 3 }
                    ? rule.CustomCfvos
                    : SpreadsheetX14XmlWriter.GetDefaultIconSetThresholds(iconName);
                for (int i = 0; i < thresholds.Count; i++)
                {
                    iconEl.Add(BuildCfvoElement(thresholds[i], s));
                }
                ruleEl.Add(iconEl);
                break;
            }

            case ConditionalRuleKind.Top10:
                if (rule.Percent) ruleEl.Add(new XAttribute("percent", "1"));
                if (rule.Bottom) ruleEl.Add(new XAttribute("bottom", "1"));
                ruleEl.Add(new XAttribute("rank", (rule.Rank ?? 10).ToString(CultureInfo.InvariantCulture)));
                break;

            case ConditionalRuleKind.AboveAverage:
                if (!rule.AboveAverageFlag) ruleEl.Add(new XAttribute("aboveAverage", "0"));
                if (rule.EqualAverage) ruleEl.Add(new XAttribute("equalAverage", "1"));
                if (rule.StdDev.HasValue) ruleEl.Add(new XAttribute("stdDev", rule.StdDev.Value.ToString(CultureInfo.InvariantCulture)));
                break;

            case ConditionalRuleKind.TimePeriod:
            {
                ExcelTimePeriod period = rule.TimePeriod ?? ExcelTimePeriod.Today;
                ruleEl.Add(new XAttribute("timePeriod", SpreadsheetX14XmlWriter.MapTimePeriod(period)));
                ruleEl.Add(new XElement(s + "formula", BuildTimePeriodFormula(period, topLeftCell)));
                break;
            }

            case ConditionalRuleKind.ContainsBlanks:
                ruleEl.Add(new XElement(s + "formula", $"LEN(TRIM({topLeftCell}))=0"));
                break;

            case ConditionalRuleKind.NotContainsBlanks:
                ruleEl.Add(new XElement(s + "formula", $"LEN(TRIM({topLeftCell}))>0"));
                break;

            case ConditionalRuleKind.BeginsWith:
            {
                string raw = rule.TextMatch ?? string.Empty;
                string esc = raw.Replace("\"", "\"\"", StringComparison.Ordinal);
                ruleEl.Add(new XAttribute("operator", "beginsWith"), new XAttribute("text", raw));
                ruleEl.Add(new XElement(s + "formula", string.Create(CultureInfo.InvariantCulture, $"LEFT({topLeftCell},{raw.Length})=\"{esc}\"")));
                break;
            }

            case ConditionalRuleKind.EndsWith:
            {
                string raw = rule.TextMatch ?? string.Empty;
                string esc = raw.Replace("\"", "\"\"", StringComparison.Ordinal);
                ruleEl.Add(new XAttribute("operator", "endsWith"), new XAttribute("text", raw));
                ruleEl.Add(new XElement(s + "formula", string.Create(CultureInfo.InvariantCulture, $"RIGHT({topLeftCell},{raw.Length})=\"{esc}\"")));
                break;
            }

            case ConditionalRuleKind.ContainsText:
            {
                string raw = rule.TextMatch ?? string.Empty;
                string esc = raw.Replace("\"", "\"\"", StringComparison.Ordinal);
                ruleEl.Add(new XAttribute("operator", "containsText"), new XAttribute("text", raw));
                ruleEl.Add(new XElement(s + "formula", $"NOT(ISERROR(SEARCH(\"{esc}\",{topLeftCell})))"));
                break;
            }
        }

        return ruleEl;
    }

    private static XElement BuildCfvoElement(ExcelCfvo cfvo, XNamespace s)
    {
        var el = new XElement(s + "cfvo", new XAttribute("type", SpreadsheetX14XmlWriter.MapCfvoType(cfvo.Type)));
        if (!string.IsNullOrEmpty(cfvo.Value))
        {
            string val = cfvo.Type == ExcelCfvoType.Formula
                ? ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(SpreadsheetAnalyticsHelper.StripLeadingEquals(cfvo.Value))
                : cfvo.Value;
            el.Add(new XAttribute("val", val));
        }
        if (!cfvo.GreaterThanOrEqual)
        {
            el.Add(new XAttribute("gte", "0"));
        }
        return el;
    }

    private static string BuildTimePeriodFormula(ExcelTimePeriod period, string topLeftCell) => period switch
    {
        ExcelTimePeriod.Today => $"FLOOR({topLeftCell},1)=TODAY()",
        ExcelTimePeriod.Yesterday => $"FLOOR({topLeftCell},1)=TODAY()-1",
        ExcelTimePeriod.Tomorrow => $"FLOOR({topLeftCell},1)=TODAY()+1",
        ExcelTimePeriod.Last7Days => $"AND(TODAY()-FLOOR({topLeftCell},1)<=6,FLOOR({topLeftCell},1)<=TODAY())",
        ExcelTimePeriod.ThisMonth => $"AND(MONTH({topLeftCell})=MONTH(TODAY()),YEAR({topLeftCell})=YEAR(TODAY()))",
        ExcelTimePeriod.LastMonth => $"AND(MONTH({topLeftCell})=MONTH(EDATE(TODAY(),-1)),YEAR({topLeftCell})=YEAR(EDATE(TODAY(),-1)))",
        ExcelTimePeriod.NextMonth => $"AND(MONTH({topLeftCell})=MONTH(EDATE(TODAY(),1)),YEAR({topLeftCell})=YEAR(EDATE(TODAY(),1)))",
        ExcelTimePeriod.ThisWeek => $"AND(TODAY()-ROUNDDOWN({topLeftCell},0)<=WEEKDAY(TODAY())-1,ROUNDDOWN({topLeftCell},0)-TODAY()<=7-WEEKDAY(TODAY()))",
        ExcelTimePeriod.LastWeek => $"AND(TODAY()-ROUNDDOWN({topLeftCell},0)>=(WEEKDAY(TODAY())),TODAY()-ROUNDDOWN({topLeftCell},0)<(WEEKDAY(TODAY())+7))",
        ExcelTimePeriod.NextWeek => $"AND(ROUNDDOWN({topLeftCell},0)-TODAY()>(7-WEEKDAY(TODAY())),ROUNDDOWN({topLeftCell},0)-TODAY()<(15-WEEKDAY(TODAY())))",
        _ => $"FLOOR({topLeftCell},1)=TODAY()"
    };

    public static XElement? BuildDataValidationsElement(WorksheetBuilder ws, XNamespace s)
    {
        if (ws.DataValidations.Count == 0)
        {
            return null;
        }

        var container = new XElement(s + "dataValidations",
            new XAttribute("count", ws.DataValidations.Count.ToString(CultureInfo.InvariantCulture)));

        foreach (DataValidationModel dv in ws.DataValidations)
        {
            var el = new XElement(s + "dataValidation",
                new XAttribute("type", dv.ValidationType));

            if (dv.Operator.HasValue)
            {
                el.Add(new XAttribute("operator", SpreadsheetAnalyticsHelper.MapOperator(dv.Operator.Value)));
            }

            el.Add(new XAttribute("allowBlank", dv.AllowBlank ? "1" : "0"));

            // ECMA-376: showDropDown="1" hides the dropdown arrow; omit when dropdown should be shown.
            if (dv.HideDropDown)
            {
                el.Add(new XAttribute("showDropDown", "1"));
            }

            if (dv.PromptTitle is not null || dv.PromptMessage is not null)
            {
                el.Add(new XAttribute("showInputMessage", "1"));
                if (!string.IsNullOrEmpty(dv.PromptTitle))
                {
                    el.Add(new XAttribute("promptTitle", OoxmlXmlSecurity.StripInvalidXmlChars(dv.PromptTitle)));
                }
                if (!string.IsNullOrEmpty(dv.PromptMessage))
                {
                    el.Add(new XAttribute("prompt", OoxmlXmlSecurity.StripInvalidXmlChars(dv.PromptMessage)));
                }
            }

            if (dv.ErrorTitle is not null || dv.ErrorMessage is not null)
            {
                string style = dv.ErrorStyle switch
                {
                    ValidationErrorStyle.Warning => "warning",
                    ValidationErrorStyle.Information => "information",
                    _ => "stop"
                };
                el.Add(new XAttribute("showErrorMessage", "1"));
                el.Add(new XAttribute("errorStyle", style));
                if (!string.IsNullOrEmpty(dv.ErrorTitle))
                {
                    el.Add(new XAttribute("errorTitle", OoxmlXmlSecurity.StripInvalidXmlChars(dv.ErrorTitle)));
                }
                if (!string.IsNullOrEmpty(dv.ErrorMessage))
                {
                    el.Add(new XAttribute("error", OoxmlXmlSecurity.StripInvalidXmlChars(dv.ErrorMessage)));
                }
            }

            el.Add(new XAttribute("sqref", OoxmlXmlSecurity.StripInvalidXmlChars(dv.Sqref)));
            string formula1 = OoxmlXmlSecurity.StripInvalidXmlChars(
                ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(
                    SpreadsheetAnalyticsHelper.StripLeadingEquals(dv.Formula1!)));
            el.Add(new XElement(s + "formula1", formula1));
            if (!string.IsNullOrEmpty(dv.Formula2))
            {
                string formula2 = OoxmlXmlSecurity.StripInvalidXmlChars(
                    ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(
                        SpreadsheetAnalyticsHelper.StripLeadingEquals(dv.Formula2)));
                el.Add(new XElement(s + "formula2", formula2));
            }

            container.Add(el);
        }

        return container;
    }

    public static XElement? BuildHyperlinksElement(
        WorksheetBuilder ws,
        OpcPackageWriter pkg,
        string sheetPart,
        XNamespace s,
        XNamespace r)
    {
        if (ws.Hyperlinks.Count == 0)
        {
            return null;
        }

        var lastIndexByCell = new Dictionary<string, int>(ws.Hyperlinks.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < ws.Hyperlinks.Count; i++)
        {
            lastIndexByCell[ws.Hyperlinks[i].CellRef] = i;
        }

        var container = new XElement(s + "hyperlinks");
        for (int i = 0; i < ws.Hyperlinks.Count; i++)
        {
            WorksheetHyperlinkModel hl = ws.Hyperlinks[i];
            if (lastIndexByCell[hl.CellRef] != i)
            {
                continue;
            }

            var el = new XElement(s + "hyperlink",
                new XAttribute("ref", hl.CellRef));

            if (!string.IsNullOrEmpty(hl.Url))
            {
                string rid = pkg.AddRelationship(sheetPart, RelHyperlink, hl.Url, isExternal: true);
                el.Add(new XAttribute(r + "id", rid));
            }
            else if (!string.IsNullOrEmpty(hl.TargetLocation))
            {
                el.Add(new XAttribute("location", hl.TargetLocation));
            }

            if (!string.IsNullOrEmpty(hl.Tooltip))
            {
                el.Add(new XAttribute("tooltip", hl.Tooltip));
            }

            if (!string.IsNullOrEmpty(hl.DisplayText) && string.IsNullOrEmpty(hl.Url))
            {
                el.Add(new XAttribute("display", hl.DisplayText));
            }

            container.Add(el);
        }

        return container;
    }

    public static XElement? EmitExcelTablesAndBuildTableParts(
        WorksheetBuilder ws,
        OpcPackageWriter pkg,
        string sheetPart,
        ref int tableCounter,
        HashSet<string> usedTableNames,
        XNamespace s,
        XNamespace r)
    {
        if (ws.ExcelTables.Count == 0)
        {
            return null;
        }

        var tableParts = new XElement(s + "tableParts",
            new XAttribute("count", ws.ExcelTables.Count.ToString(CultureInfo.InvariantCulture)));

        foreach (ExcelTableModel tbl in ws.ExcelTables)
        {
            tableCounter++;
            string safeName = SanitizeUniqueTableName(tbl.Name, usedTableNames, tableCounter);
            (int r1, int c1, int r2, int c2) = SpreadsheetAnalyticsHelper.ParseRangeRef(tbl.Range);
            int colCount = c2 - c1 + 1;

            var tableColumns = new XElement(s + "tableColumns",
                new XAttribute("count", colCount.ToString(CultureInfo.InvariantCulture)));
            var usedColHeaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int c = c1; c <= c2; c++)
            {
                int colId = c - c1 + 1;
                string header = tbl.HasHeaderRow
                    ? ExtractCellHeaderText(ws, r1, c, colId)
                    : $"Column{colId.ToString(CultureInfo.InvariantCulture)}";
                string uniqueHeader = EnsureUniqueName(header, usedColHeaders);
                var colEl = new XElement(s + "tableColumn",
                    new XAttribute("id", colId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", uniqueHeader));

                if (tbl.ColumnConfigs is not null && tbl.ColumnConfigs.TryGetValue(colId, out ExcelTableColumnOptions? colCfg))
                {
                    if (!string.IsNullOrWhiteSpace(colCfg.TotalsRowLabel))
                    {
                        colEl.Add(new XAttribute("totalsRowLabel", OoxmlXmlSecurity.StripInvalidXmlChars(colCfg.TotalsRowLabel.Trim())));
                    }

                    ExcelTableTotalsFunction effectiveFn = !string.IsNullOrWhiteSpace(colCfg.TotalsRowFormula)
                        ? ExcelTableTotalsFunction.Custom
                        : colCfg.TotalsRowFunction;
                    if (effectiveFn != ExcelTableTotalsFunction.None)
                    {
                        colEl.Add(new XAttribute("totalsRowFunction", SpreadsheetX14XmlWriter.MapTotalsFunction(effectiveFn)));
                    }

                    // Strict ECMA-376 CT_TableColumn child order: calculatedColumnFormula before totalsRowFormula.
                    if (!string.IsNullOrWhiteSpace(colCfg.CalculatedColumnFormula))
                    {
                        string calcF = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(
                            SpreadsheetAnalyticsHelper.StripLeadingEquals(colCfg.CalculatedColumnFormula));
                        colEl.Add(new XElement(s + "calculatedColumnFormula", calcF));
                    }

                    if (!string.IsNullOrWhiteSpace(colCfg.TotalsRowFormula))
                    {
                        string totF = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(
                            SpreadsheetAnalyticsHelper.StripLeadingEquals(colCfg.TotalsRowFormula));
                        colEl.Add(new XElement(s + "totalsRowFormula", totF));
                    }
                }

                tableColumns.Add(colEl);
            }

            var tableRoot = new XElement(s + "table",
                new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName),
                new XAttribute("id", tableCounter.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("name", safeName),
                new XAttribute("displayName", safeName),
                new XAttribute("ref", tbl.Range));

            if (!tbl.HasHeaderRow)
            {
                tableRoot.Add(new XAttribute("headerRowCount", "0"));
            }

            if (tbl.ShowTotalsRow)
            {
                tableRoot.Add(new XAttribute("totalsRowCount", "1"));
                tableRoot.Add(new XAttribute("totalsRowShown", "1"));
            }
            else
            {
                tableRoot.Add(new XAttribute("totalsRowShown", "0"));
            }

            if (tbl.HasHeaderRow)
            {
                string filterRef = tbl.ShowTotalsRow && r2 > r1
                    ? $"{SpreadsheetReferenceHelper.ToCellRef(r1, c1)}:{SpreadsheetReferenceHelper.ToCellRef(r2 - 1, c2)}"
                    : tbl.Range;
                tableRoot.Add(new XElement(s + "autoFilter", new XAttribute("ref", filterRef)));
            }

            tableRoot.Add(tableColumns);
            tableRoot.Add(new XElement(s + "tableStyleInfo",
                new XAttribute("name", tbl.StyleName),
                new XAttribute("showFirstColumn", tbl.ShowFirstColumn ? "1" : "0"),
                new XAttribute("showLastColumn", tbl.ShowLastColumn ? "1" : "0"),
                new XAttribute("showRowStripes", tbl.ShowRowStripes ? "1" : "0"),
                new XAttribute("showColumnStripes", tbl.ShowColumnStripes ? "1" : "0")));

            string tablePart = $"xl/tables/table{tableCounter}.xml";
            pkg.AddXmlPart(
                tablePart,
                new XDocument(new XDeclaration("1.0", "utf-8", "yes"), tableRoot),
                "application/vnd.openxmlformats-officedocument.spreadsheetml.table+xml");

            string rid = pkg.AddRelationship(sheetPart, RelTable, $"../tables/table{tableCounter}.xml");
            tableParts.Add(new XElement(s + "tablePart", new XAttribute(r + "id", rid)));
        }

        return tableParts;
    }

    internal static string ExtractCellHeaderText(WorksheetBuilder ws, int row, int col, int fallbackColIndex)
    {
        if (ws.Cells.TryGetValue((row, col), out SpreadsheetCellBuilder? cell))
        {
            string? raw = cell.ValueKind switch
            {
                SpreadsheetCellValueKind.Text or SpreadsheetCellValueKind.RichText => cell.StringValue,
                SpreadsheetCellValueKind.Number => cell.ResolveExactNumericText() ?? cell.NumericValue.ToString("G17", CultureInfo.InvariantCulture),
                SpreadsheetCellValueKind.Boolean => cell.BoolValue ? "TRUE" : "FALSE",
                SpreadsheetCellValueKind.Formula => cell.FormulaText,
                _ => null
            };
            if (!string.IsNullOrWhiteSpace(raw))
            {
                return OoxmlXmlSecurity.StripInvalidXmlChars(raw.Trim());
            }
        }

        return $"Column{fallbackColIndex.ToString(CultureInfo.InvariantCulture)}";
    }

    private static string SanitizeUniqueTableName(string rawName, HashSet<string> usedNames, int index)
    {
        var sb = new StringBuilder(rawName.Length);
        foreach (char ch in rawName.Trim())
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '.' ? ch : '_');
        }

        string candidate = sb.ToString();
        if (candidate.Length == 0)
        {
            candidate = $"Table{index.ToString(CultureInfo.InvariantCulture)}";
        }
        else if (!char.IsLetter(candidate[0]) && candidate[0] != '_')
        {
            candidate = "T_" + candidate;
        }
        else if (A1Notation.NeedsSheetQuoting(candidate))
        {
            candidate = "T_" + candidate;
        }

        return EnsureUniqueName(candidate, usedNames);
    }

    private static string EnsureUniqueName(string baseName, HashSet<string> usedNames)
    {
        string unique = baseName;
        int suffix = 2;
        while (!usedNames.Add(unique))
        {
            unique = $"{baseName}{suffix++}";
        }
        return unique;
    }
}
