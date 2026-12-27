using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Charts;

namespace Morion.Document.Spreadsheet;

internal static class SpreadsheetDrawingsXmlWriter
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Cx = ExtendedChartXmlWriter.ChartExNamespace;
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    internal const string RelChart = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart";
    internal const string RelDrawing = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing";
    internal const string RelChartsheet = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chartsheet";

    internal const string CtChart = "application/vnd.openxmlformats-officedocument.drawingml.chart+xml";
    internal const string CtDrawing = "application/vnd.openxmlformats-officedocument.drawing+xml";
    internal const string CtChartsheet = "application/vnd.openxmlformats-officedocument.spreadsheetml.chartsheet+xml";

    private const string ChartUri = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    internal static void AppendExtendedDrawingObjects(
        XElement wsDr,
        WorksheetBuilder ws,
        OpcPackageWriter pkg,
        string drawingPart,
        ref int extendedChartCounter,
        ref int diagramCounter,
        ref uint shapeId,
        XNamespace xdr,
        XNamespace a,
        XNamespace r)
    {
        for (int i = 0; i < ws.Shapes.Count; i++)
        {
            SpreadsheetShapeOptions shape = ws.Shapes[i];
            XElement shapeEl = BuildShapeElement(shape, ref shapeId, inGroup: false, xdr, a);
            wsDr.Add(WrapInAnchor(shape.Anchor, shapeEl, xdr));
        }

        for (int i = 0; i < ws.Connectors.Count; i++)
        {
            SpreadsheetConnectorOptions conn = ws.Connectors[i];
            XElement connEl = BuildConnectorElement(conn, ref shapeId, inGroup: false, xdr, a);
            wsDr.Add(WrapInAnchor(conn.Anchor, connEl, xdr));
        }

        for (int i = 0; i < ws.ShapeGroups.Count; i++)
        {
            SpreadsheetGroupOptions grp = ws.ShapeGroups[i];
            XElement grpEl = BuildGroupElement(grp, ref shapeId, xdr, a);
            wsDr.Add(WrapInAnchor(grp.Anchor, grpEl, xdr));
        }

        for (int i = 0; i < ws.ExtendedCharts.Count; i++)
        {
            WorksheetExtendedChartModel extChart = ws.ExtendedCharts[i];
            XElement frameEl = EmitExtendedChartGraphicFrame(
                extChart.Model, extChart.Name, pkg, drawingPart, ref extendedChartCounter, ref shapeId, xdr, a, r);
            wsDr.Add(WrapInAnchor(extChart.Anchor, frameEl, xdr));
        }

        for (int i = 0; i < ws.SmartArtDiagrams.Count; i++)
        {
            WorksheetSmartArtModel sa = ws.SmartArtDiagrams[i];
            XElement frameEl = SpreadsheetAdvancedPartsXmlWriter.EmitSmartArtGraphicFrame(
                sa, pkg, drawingPart, ref diagramCounter, ref shapeId, xdr, a, r);
            wsDr.Add(WrapInAnchor(sa.Anchor, frameEl, xdr));
        }
    }

    internal static XElement WrapInAnchor(SpreadsheetDrawingAnchor anchor, XElement objectElement, XNamespace xdr)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        switch (anchor.Kind)
        {
            case SpreadsheetAnchorKind.OneCell:
                return new XElement(xdr + "oneCellAnchor",
                    new XElement(xdr + "from",
                        new XElement(xdr + "col", Math.Max(0, anchor.FromCol1Based - 1).ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "colOff", Math.Max(0L, anchor.FromColOffEmu).ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "row", Math.Max(0, anchor.FromRow1Based - 1).ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "rowOff", Math.Max(0L, anchor.FromRowOffEmu).ToString(CultureInfo.InvariantCulture))),
                    new XElement(xdr + "ext",
                        new XAttribute("cx", Math.Max(1L, anchor.WidthEmu).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", Math.Max(1L, anchor.HeightEmu).ToString(CultureInfo.InvariantCulture))),
                    objectElement,
                    new XElement(xdr + "clientData"));

            case SpreadsheetAnchorKind.Absolute:
                return new XElement(xdr + "absoluteAnchor",
                    new XElement(xdr + "pos",
                        new XAttribute("x", Math.Max(0L, anchor.PosXEmu).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("y", Math.Max(0L, anchor.PosYEmu).ToString(CultureInfo.InvariantCulture))),
                    new XElement(xdr + "ext",
                        new XAttribute("cx", Math.Max(1L, anchor.WidthEmu).ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", Math.Max(1L, anchor.HeightEmu).ToString(CultureInfo.InvariantCulture))),
                    objectElement,
                    new XElement(xdr + "clientData"));

            default:
            {
                int fromCol = Math.Max(0, anchor.FromCol1Based - 1);
                int fromRow = Math.Max(0, anchor.FromRow1Based - 1);
                int toCol = Math.Max(fromCol, anchor.ToCol1Based - 1);
                int toRow = Math.Max(fromRow, anchor.ToRow1Based - 1);
                var twoCell = new XElement(xdr + "twoCellAnchor");
                if (anchor.EditAs.HasValue)
                {
                    twoCell.Add(new XAttribute("editAs", MapEditAs(anchor.EditAs.Value)));
                }
                twoCell.Add(
                    new XElement(xdr + "from",
                        new XElement(xdr + "col", fromCol.ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "colOff", Math.Max(0L, anchor.FromColOffEmu).ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "row", fromRow.ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "rowOff", Math.Max(0L, anchor.FromRowOffEmu).ToString(CultureInfo.InvariantCulture))),
                    new XElement(xdr + "to",
                        new XElement(xdr + "col", toCol.ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "colOff", Math.Max(0L, anchor.ToColOffEmu).ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "row", toRow.ToString(CultureInfo.InvariantCulture)),
                        new XElement(xdr + "rowOff", Math.Max(0L, anchor.ToRowOffEmu).ToString(CultureInfo.InvariantCulture))),
                    objectElement,
                    new XElement(xdr + "clientData"));
                return twoCell;
            }
        }
    }

    internal static XElement BuildShapeElement(
        SpreadsheetShapeOptions opts,
        ref uint shapeId,
        bool inGroup,
        XNamespace xdr,
        XNamespace a)
    {
        uint id = shapeId++;
        string name = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(opts.Name) ? $"Shape {id.ToString(CultureInfo.InvariantCulture)}" : opts.Name.Trim());
        string prst = string.IsNullOrWhiteSpace(opts.PresetGeometry) ? "rect" : opts.PresetGeometry.Trim();

        long x = inGroup ? Math.Max(0L, opts.GroupOffsetXEmu) : 0L;
        long y = inGroup ? Math.Max(0L, opts.GroupOffsetYEmu) : 0L;
        long cx = inGroup ? Math.Max(1L, opts.GroupWidthEmu) : 0L;
        long cy = inGroup ? Math.Max(1L, opts.GroupHeightEmu) : 0L;

        var spPr = new XElement(xdr + "spPr",
            new XElement(a + "xfrm",
                new XElement(a + "off",
                    new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                new XElement(a + "ext",
                    new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
            new XElement(a + "prstGeom",
                new XAttribute("prst", prst),
                new XElement(a + "avLst")));

        if (!string.IsNullOrWhiteSpace(opts.FillColorHex))
        {
            spPr.Add(new XElement(a + "solidFill",
                new XElement(a + "srgbClr", new XAttribute("val", DocumentColor.NormalizeHex(opts.FillColorHex)))));
        }
        else
        {
            spPr.Add(new XElement(a + "noFill"));
        }

        if (!string.IsNullOrWhiteSpace(opts.OutlineColorHex) && opts.OutlineWidthPt > 0.0)
        {
            long lineWidthEmu = Math.Max(1270L, (long)Math.Round(opts.OutlineWidthPt * 12700.0));
            spPr.Add(new XElement(a + "ln",
                new XAttribute("w", lineWidthEmu.ToString(CultureInfo.InvariantCulture)),
                new XElement(a + "solidFill",
                    new XElement(a + "srgbClr", new XAttribute("val", DocumentColor.NormalizeHex(opts.OutlineColorHex))))));
        }

        var sp = new XElement(xdr + "sp",
            new XAttribute("macro", string.Empty),
            new XAttribute("textlink", string.Empty),
            new XElement(xdr + "nvSpPr",
                new XElement(xdr + "cNvPr",
                    new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", name)),
                new XElement(xdr + "cNvSpPr")),
            spPr);

        if (!string.IsNullOrEmpty(opts.Text))
        {
            int szHundredths = Math.Max(100, (int)Math.Round((opts.FontSizePt > 0 ? opts.FontSizePt : 11.0) * 100.0));
            var rPr = new XElement(a + "rPr",
                new XAttribute("lang", "en-US"),
                new XAttribute("sz", szHundredths.ToString(CultureInfo.InvariantCulture)));
            if (opts.Bold) rPr.Add(new XAttribute("b", "1"));
            if (!string.IsNullOrWhiteSpace(opts.FontColorHex))
            {
                rPr.Add(new XElement(a + "solidFill",
                    new XElement(a + "srgbClr", new XAttribute("val", DocumentColor.NormalizeHex(opts.FontColorHex)))));
            }

            sp.Add(new XElement(xdr + "txBody",
                new XElement(a + "bodyPr",
                    new XAttribute("vertOverflow", "clip"),
                    new XAttribute("horzOverflow", "clip"),
                    new XAttribute("wrap", "square"),
                    new XAttribute("anchor", "ctr")),
                new XElement(a + "lstStyle"),
                new XElement(a + "p",
                    new XElement(a + "r",
                        rPr,
                        new XElement(a + "t", OoxmlXmlSecurity.StripInvalidXmlChars(opts.Text))))));
        }

        return sp;
    }

    internal static XElement BuildConnectorElement(
        SpreadsheetConnectorOptions opts,
        ref uint shapeId,
        bool inGroup,
        XNamespace xdr,
        XNamespace a)
    {
        uint id = shapeId++;
        string name = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(opts.Name) ? $"Connector {id.ToString(CultureInfo.InvariantCulture)}" : opts.Name.Trim());
        string prst = string.IsNullOrWhiteSpace(opts.PresetGeometry) ? "straightConnector1" : opts.PresetGeometry.Trim();

        long x = inGroup ? Math.Max(0L, opts.GroupOffsetXEmu) : 0L;
        long y = inGroup ? Math.Max(0L, opts.GroupOffsetYEmu) : 0L;
        long cx = inGroup ? Math.Max(0L, opts.GroupWidthEmu) : 0L;
        long cy = inGroup ? Math.Max(0L, opts.GroupHeightEmu) : 0L;

        var xfrm = new XElement(a + "xfrm");
        if (opts.FlipHorizontal) xfrm.Add(new XAttribute("flipH", "1"));
        if (opts.FlipVertical) xfrm.Add(new XAttribute("flipV", "1"));
        xfrm.Add(
            new XElement(a + "off",
                new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
            new XElement(a + "ext",
                new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))));

        long lineWidthEmu = Math.Max(1270L, (long)Math.Round((opts.LineWidthPt > 0 ? opts.LineWidthPt : 1.5) * 12700.0));
        var ln = new XElement(a + "ln",
            new XAttribute("w", lineWidthEmu.ToString(CultureInfo.InvariantCulture)),
            new XElement(a + "solidFill",
                new XElement(a + "srgbClr", new XAttribute("val", DocumentColor.NormalizeHex(
                    string.IsNullOrWhiteSpace(opts.LineColorHex) ? "2F5597" : opts.LineColorHex)))));
        if (opts.HeadArrow) ln.Add(new XElement(a + "headEnd", new XAttribute("type", "triangle")));
        if (opts.TailArrow) ln.Add(new XElement(a + "tailEnd", new XAttribute("type", "triangle")));

        return new XElement(xdr + "cxnSp",
            new XAttribute("macro", string.Empty),
            new XElement(xdr + "nvCxnSpPr",
                new XElement(xdr + "cNvPr",
                    new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", name)),
                new XElement(xdr + "cNvCxnSpPr")),
            new XElement(xdr + "spPr",
                xfrm,
                new XElement(a + "prstGeom",
                    new XAttribute("prst", prst),
                    new XElement(a + "avLst")),
                ln));
    }

    internal static XElement BuildGroupElement(
        SpreadsheetGroupOptions opts,
        ref uint shapeId,
        XNamespace xdr,
        XNamespace a)
    {
        uint id = shapeId++;
        string name = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(opts.Name) ? $"Group {id.ToString(CultureInfo.InvariantCulture)}" : opts.Name.Trim());

        long maxX = 1_828_800;
        long maxY = 914_400;
        for (int i = 0; i < opts.Shapes.Count; i++)
        {
            maxX = Math.Max(maxX, Math.Max(0L, opts.Shapes[i].GroupOffsetXEmu) + Math.Max(1L, opts.Shapes[i].GroupWidthEmu));
            maxY = Math.Max(maxY, Math.Max(0L, opts.Shapes[i].GroupOffsetYEmu) + Math.Max(1L, opts.Shapes[i].GroupHeightEmu));
        }
        for (int i = 0; i < opts.Connectors.Count; i++)
        {
            maxX = Math.Max(maxX, Math.Max(0L, opts.Connectors[i].GroupOffsetXEmu) + Math.Max(0L, opts.Connectors[i].GroupWidthEmu));
            maxY = Math.Max(maxY, Math.Max(0L, opts.Connectors[i].GroupOffsetYEmu) + Math.Max(0L, opts.Connectors[i].GroupHeightEmu));
        }

        var grp = new XElement(xdr + "grpSp",
            new XElement(xdr + "nvGrpSpPr",
                new XElement(xdr + "cNvPr",
                    new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", name)),
                new XElement(xdr + "cNvGrpSpPr")),
            new XElement(xdr + "grpSpPr",
                new XElement(a + "xfrm",
                    new XElement(a + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                    new XElement(a + "ext",
                        new XAttribute("cx", maxX.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", maxY.ToString(CultureInfo.InvariantCulture))),
                    new XElement(a + "chOff", new XAttribute("x", "0"), new XAttribute("y", "0")),
                    new XElement(a + "chExt",
                        new XAttribute("cx", maxX.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", maxY.ToString(CultureInfo.InvariantCulture))))));

        for (int i = 0; i < opts.Shapes.Count; i++)
            grp.Add(BuildShapeElement(opts.Shapes[i], ref shapeId, inGroup: true, xdr, a));
        for (int i = 0; i < opts.Connectors.Count; i++)
            grp.Add(BuildConnectorElement(opts.Connectors[i], ref shapeId, inGroup: true, xdr, a));
        for (int i = 0; i < opts.SubGroups.Count; i++)
            grp.Add(BuildGroupElement(opts.SubGroups[i], ref shapeId, xdr, a));

        return grp;
    }

    internal static XElement EmitExtendedChartGraphicFrame(
        ExtendedChartModel model,
        string? name,
        OpcPackageWriter pkg,
        string drawingPart,
        ref int extendedChartCounter,
        ref uint shapeId,
        XNamespace xdr,
        XNamespace a,
        XNamespace r)
    {
        extendedChartCounter++;
        string chartExPart = $"xl/charts/chartEx{extendedChartCounter.ToString(CultureInfo.InvariantCulture)}.xml";
        string chartExXml = ExtendedChartXmlWriter.BuildChartExXml(model);
        pkg.AddUtf8XmlPart(chartExPart, Utf8NoBom.GetBytes(chartExXml), ExtendedChartXmlWriter.ChartExContentType);
        string rid = pkg.AddRelationship(
            drawingPart,
            ExtendedChartXmlWriter.ChartExRelType,
            $"../charts/chartEx{extendedChartCounter.ToString(CultureInfo.InvariantCulture)}.xml");

        uint id = shapeId++;
        string displayName = OoxmlXmlSecurity.StripInvalidXmlChars(
            string.IsNullOrWhiteSpace(name) ? $"ExtendedChart {extendedChartCounter.ToString(CultureInfo.InvariantCulture)}" : name.Trim());

        return new XElement(xdr + "graphicFrame",
            new XAttribute("macro", string.Empty),
            new XElement(xdr + "nvGraphicFramePr",
                new XElement(xdr + "cNvPr",
                    new XAttribute("id", id.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", displayName)),
                new XElement(xdr + "cNvGraphicFramePr")),
            new XElement(xdr + "xfrm",
                new XElement(a + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(a + "ext", new XAttribute("cx", "0"), new XAttribute("cy", "0"))),
            new XElement(a + "graphic",
                new XElement(a + "graphicData",
                    new XAttribute("uri", ExtendedChartXmlWriter.ChartExNamespace),
                    new XElement(Cx + "chart",
                        new XAttribute(XNamespace.Xmlns + "cx", ExtendedChartXmlWriter.ChartExNamespace),
                        new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName),
                        new XAttribute(r + "id", rid)))));
    }

    internal static string EmitChartSheet(
        ExcelChartSheetOptions options,
        int chartSheetNumber,
        bool isFirstTab,
        OpcPackageWriter pkg,
        ref int drawingCounter,
        ref int chartCounter,
        ref int chartStyleCounter,
        ref int chartColorStyleCounter,
        ref int chartDrawingCounter,
        ref int extendedChartCounter,
        XNamespace s,
        XNamespace xdr,
        XNamespace a,
        XNamespace r)
    {
        string csPart = $"xl/chartsheets/sheet{chartSheetNumber.ToString(CultureInfo.InvariantCulture)}.xml";
        drawingCounter++;
        string drawingPart = $"xl/drawings/drawing{drawingCounter.ToString(CultureInfo.InvariantCulture)}.xml";

        uint shapeId = 2;
        XElement graphicFrame;
        if (options.ExtendedChart is not null)
        {
            graphicFrame = EmitExtendedChartGraphicFrame(
                options.ExtendedChart,
                options.Name,
                pkg,
                drawingPart,
                ref extendedChartCounter,
                ref shapeId,
                xdr,
                a,
                r);
        }
        else if (options.Chart is not null)
        {
            string chartRid = SpreadsheetAdvancedPartsXmlWriter.EmitChartPartWithCompanions(
                options.Chart,
                pkg,
                drawingPart,
                ref chartCounter,
                ref chartStyleCounter,
                ref chartColorStyleCounter,
                ref chartDrawingCounter);

            graphicFrame = new XElement(xdr + "graphicFrame",
                new XAttribute("macro", string.Empty),
                new XElement(xdr + "nvGraphicFramePr",
                    new XElement(xdr + "cNvPr",
                        new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("name", OoxmlXmlSecurity.StripInvalidXmlChars(options.Name))),
                    new XElement(xdr + "cNvGraphicFramePr")),
                new XElement(xdr + "xfrm",
                    new XElement(a + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                    new XElement(a + "ext", new XAttribute("cx", "0"), new XAttribute("cy", "0"))),
                new XElement(a + "graphic",
                    new XElement(a + "graphicData",
                        new XAttribute("uri", ChartUri),
                        new XElement(C + "chart",
                            new XAttribute(XNamespace.Xmlns + "c", C.NamespaceName),
                            new XAttribute(r + "id", chartRid)))));
        }
        else
        {
            throw new InvalidOperationException($"Chartsheet '{options.Name}' must configure either Chart or ExtendedChart.");
        }

        var wsDr = new XElement(xdr + "wsDr",
            new XAttribute(XNamespace.Xmlns + "xdr", xdr.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", a.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName),
            new XElement(xdr + "absoluteAnchor",
                new XElement(xdr + "pos", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(xdr + "ext", new XAttribute("cx", "9144000"), new XAttribute("cy", "5486400")),
                graphicFrame,
                new XElement(xdr + "clientData")));

        pkg.AddXmlPart(drawingPart, new XDocument(new XDeclaration("1.0", "utf-8", "yes"), wsDr), CtDrawing);
        string drawingRid = pkg.AddRelationship(
            csPart,
            RelDrawing,
            $"../drawings/drawing{drawingCounter.ToString(CultureInfo.InvariantCulture)}.xml");

        // Strict CT_Chartsheet child order: sheetPr, sheetViews (1..1), pageMargins, pageSetup, drawing (1..1)
        var csRoot = new XElement(s + "chartsheet",
            new XAttribute(XNamespace.Xmlns + "x", s.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", r.NamespaceName));

        if (!string.IsNullOrWhiteSpace(options.TabColorHex))
        {
            csRoot.Add(new XElement(s + "sheetPr",
                new XElement(s + "tabColor", new XAttribute("rgb", DocumentColor.NormalizeArgbHex(options.TabColorHex)))));
        }

        var sheetView = new XElement(s + "sheetView", new XAttribute("workbookViewId", "0"));
        if (isFirstTab) sheetView.Add(new XAttribute("tabSelected", "1"));
        if (options.ZoomToFit) sheetView.Add(new XAttribute("zoomToFit", "1"));
        csRoot.Add(new XElement(s + "sheetViews", sheetView));
        csRoot.Add(new XElement(s + "pageMargins",
            new XAttribute("left", "0.7"),
            new XAttribute("right", "0.7"),
            new XAttribute("top", "0.75"),
            new XAttribute("bottom", "0.75"),
            new XAttribute("header", "0.3"),
            new XAttribute("footer", "0.3")));
        csRoot.Add(new XElement(s + "drawing", new XAttribute(r + "id", drawingRid)));

        pkg.AddXmlPart(csPart, new XDocument(new XDeclaration("1.0", "utf-8", "yes"), csRoot), CtChartsheet);
        return pkg.AddRelationship(
            "xl/workbook.xml",
            RelChartsheet,
            $"chartsheets/sheet{chartSheetNumber.ToString(CultureInfo.InvariantCulture)}.xml");
    }

    internal static string MapEditAs(SpreadsheetTwoCellEditAs editAs) => editAs switch
    {
        SpreadsheetTwoCellEditAs.OneCell => "oneCell",
        SpreadsheetTwoCellEditAs.Absolute => "absolute",
        _ => "twoCell"
    };

    internal static SpreadsheetTwoCellEditAs? ParseEditAs(string? raw) => raw switch
    {
        "twoCell" => SpreadsheetTwoCellEditAs.TwoCell,
        "oneCell" => SpreadsheetTwoCellEditAs.OneCell,
        "absolute" => SpreadsheetTwoCellEditAs.Absolute,
        _ => null
    };
}
