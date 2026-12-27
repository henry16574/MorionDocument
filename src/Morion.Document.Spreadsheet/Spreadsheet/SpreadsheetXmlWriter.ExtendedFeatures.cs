using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;
using Morion.Document.Media;

namespace Morion.Document.Spreadsheet;

internal static partial class SpreadsheetXmlWriter
{
    private static XDocument BuildDrawingXml(
        WorksheetBuilder ws,
        OpcPackageWriter pkg,
        string drawingPart,
        ref int mediaCounter,
        ref int chartCounter,
        ref int chartStyleCounter,
        ref int chartColorStyleCounter,
        ref int chartDrawingCounter,
        ref int extendedChartCounter,
        ref int diagramCounter)
    {
        List<WorksheetImageModel> images = ws.Images;
        List<WorksheetChartModel> charts = ws.Charts;
        var wsDr = new XElement(Xdr + "wsDr",
            new XAttribute(XNamespace.Xmlns + "xdr", Xdr.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));

        uint shapeId = 1;
        foreach (WorksheetImageModel img in images)
        {
            byte[] imgBytes = img.Bytes;
            OoxmlImageInfo imgInfo = img.Info;
            int wPx = img.WidthPx > 0 ? img.WidthPx : imgInfo.WidthPx;
            int hPx = img.HeightPx > 0 ? img.HeightPx : imgInfo.HeightPx;
            DocumentImageEffectOptions? eff = img.Effects is { HasAnyEffect: true } rawEff ? rawEff.ResolveEffective() : null;

            string rid;
            string? svgRid = null;
            bool rasterProcessed = false;

            if (imgInfo.Format == OoxmlImageFormat.Svg)
            {
                mediaCounter++;
                string svgPath = $"xl/media/image{mediaCounter}.svg";
                pkg.AddBinaryPart(svgPath, imgBytes, "svg", "image/svg+xml");
                svgRid = pkg.AddRelationship(drawingPart, RelImage, $"../media/image{mediaCounter}.svg");

                byte[] pngBytes = OoxmlSvgFallbackRenderer.BuildSvgFallbackPng(imgBytes, wPx, hPx);
                if (eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(pngBytes, eff))
                {
                    pngBytes = DocumentImageEffectProcessor.Apply(pngBytes, eff);
                    rasterProcessed = true;
                }

                mediaCounter++;
                string pngPath = $"xl/media/image{mediaCounter}.png";
                pkg.AddBinaryPart(pngPath, pngBytes, "png", "image/png");
                rid = pkg.AddRelationship(drawingPart, RelImage, $"../media/image{mediaCounter}.png");
            }
            else
            {
                rasterProcessed = eff is not null && DocumentImageEffectProcessor.IsRasterEffectProcessed(imgBytes, eff);
                if (rasterProcessed)
                {
                    imgBytes = DocumentImageEffectProcessor.Apply(imgBytes, eff);
                    imgInfo = OoxmlImageHelper.Inspect(imgBytes);
                }

                mediaCounter++;
                string mediaPath = $"xl/media/image{mediaCounter}.{imgInfo.Extension}";
                pkg.AddBinaryPart(mediaPath, imgBytes, imgInfo.Extension, imgInfo.ContentType);
                rid = pkg.AddRelationship(drawingPart, RelImage, $"../media/image{mediaCounter}.{imgInfo.Extension}");
            }

            long cx = OoxmlUnits.PixelsToEmu(wPx);
            long cy = OoxmlUnits.PixelsToEmu(hPx);
            string idStr = (shapeId++).ToString(CultureInfo.InvariantCulture);

            wsDr.Add(BuildOneCellAnchorElement(img.FromCol1Based, img.FromRow1Based, cx, cy, idStr, rid, eff, rasterProcessed, svgRid));
        }

        foreach (WorksheetChartModel chart in charts)
        {
            wsDr.Add(SpreadsheetAnalyticsXmlWriter.BuildChartAnchor(
                chart, pkg, drawingPart, ref chartCounter,
                ref chartStyleCounter, ref chartColorStyleCounter, ref chartDrawingCounter,
                ref shapeId, Xdr, A, R));
        }

        SpreadsheetDrawingsXmlWriter.AppendExtendedDrawingObjects(
            wsDr, ws, pkg, drawingPart, ref extendedChartCounter, ref diagramCounter, ref shapeId, Xdr, A, R);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), wsDr);
    }

    internal static XElement BuildOneCellAnchorElement(
        int fromCol1Based,
        int fromRow1Based,
        long cx,
        long cy,
        string idStr,
        string rid,
        DocumentImageEffectOptions? eff,
        bool rasterProcessed,
        string? svgRid = null)
    {
        var blip = new XElement(A + "blip", new XAttribute(R + "embed", rid));
        var spPr = new XElement(Xdr + "spPr",
            new XElement(A + "xfrm",
                new XElement(A + "off", new XAttribute("x", "0"), new XAttribute("y", "0")),
                new XElement(A + "ext",
                    new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
            new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")));
        DrawingMlImageEffectWriter.ApplyToBlipAndShapePr(blip, spPr, eff, rasterProcessed);
        if (!string.IsNullOrEmpty(svgRid))
        {
            if (blip.Element(A + "extLst") is { } existingExtLst)
            {
                var tempBlip = new XElement(A + "blip");
                DrawingMlBlipHelper.AppendSvgBlipExtension(tempBlip, svgRid);
                foreach (XElement ext in tempBlip.Element(A + "extLst")!.Elements())
                {
                    existingExtLst.Add(new XElement(ext));
                }
            }
            else
            {
                DrawingMlBlipHelper.AppendSvgBlipExtension(blip, svgRid);
            }
        }

        return new XElement(Xdr + "oneCellAnchor",
            new XElement(Xdr + "from",
                new XElement(Xdr + "col", (fromCol1Based - 1).ToString(CultureInfo.InvariantCulture)),
                new XElement(Xdr + "colOff", "0"),
                new XElement(Xdr + "row", (fromRow1Based - 1).ToString(CultureInfo.InvariantCulture)),
                new XElement(Xdr + "rowOff", "0")),
            new XElement(Xdr + "ext",
                new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture))),
            new XElement(Xdr + "pic",
                new XElement(Xdr + "nvPicPr",
                    new XElement(Xdr + "cNvPr", new XAttribute("id", idStr), new XAttribute("name", $"Picture {idStr}")),
                    new XElement(Xdr + "cNvPicPr", new XElement(A + "picLocks", new XAttribute("noChangeAspect", "1")))),
                new XElement(Xdr + "blipFill",
                    blip,
                    new XElement(A + "stretch", new XElement(A + "fillRect"))),
                spPr),
            new XElement(Xdr + "clientData"));
    }

    private static (Dictionary<string, (int CacheId, int TabId)> PivotLookup, Dictionary<string, int> TableIdLookup)
        BuildSlicerTargetLookups(WorkbookBuilder workbook)
    {
        var pivotLookup = new Dictionary<string, (int CacheId, int TabId)>(StringComparer.OrdinalIgnoreCase);
        var tableIdLookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int pivotSeq = 0;
        int tableSeq = 0;

        for (int i = 0; i < workbook.Sheets.Count; i++)
        {
            int tabId = i + 1;
            WorksheetBuilder ws = workbook.Sheets[i];
            foreach (PivotTableBuilder pt in ws.PivotTables)
            {
                pivotSeq++;
                pivotLookup.TryAdd(pt.PivotName, (pivotSeq, tabId));
            }

            foreach (ExcelTableModel tbl in ws.ExcelTables)
            {
                tableSeq++;
                tableIdLookup.TryAdd(tbl.Name, tableSeq);
            }
        }

        return (pivotLookup, tableIdLookup);
    }

    private static void EmitCustomPropertiesIfPresent(WorkbookBuilder workbook, OpcPackageWriter pkg)
    {
        if (workbook.Metadata.CustomProperties.Count == 0)
        {
            return;
        }

        XDocument customDoc = OoxmlCustomPropertiesCodec.WriteCustomPropertiesXml(workbook.Metadata.CustomProperties);
        pkg.AddXmlPart(
            OoxmlCustomPropertiesCodec.CustomPropertiesPartPath,
            customDoc,
            OoxmlCustomPropertiesCodec.CustomPropertiesContentType);
        pkg.AddRelationship(
            string.Empty,
            OoxmlCustomPropertiesCodec.CustomPropertiesRelationshipType,
            OoxmlCustomPropertiesCodec.CustomPropertiesPartPath);
    }

    private static void EmitChartSheets(
        WorkbookBuilder workbook,
        OpcPackageWriter pkg,
        List<(string Name, int SheetId, string RelId, WorksheetVisibility Visibility)> sheetEntries,
        ref int drawingCounter,
        ref int chartCounter,
        ref int chartStyleCounter,
        ref int chartColorStyleCounter,
        ref int chartDrawingCounter,
        ref int extendedChartCounter)
    {
        IReadOnlyList<ExcelChartSheetOptions> chartSheets = workbook.ChartSheets;
        for (int i = 0; i < chartSheets.Count; i++)
        {
            ExcelChartSheetOptions cs = chartSheets[i];
            int chartSheetNum = i + 1;
            int sheetId = sheetEntries.Count + 1;
            bool isFirstTab = sheetEntries.Count == 0;
            string csRelId = SpreadsheetDrawingsXmlWriter.EmitChartSheet(
                cs,
                chartSheetNum,
                isFirstTab,
                pkg,
                ref drawingCounter,
                ref chartCounter,
                ref chartStyleCounter,
                ref chartColorStyleCounter,
                ref chartDrawingCounter,
                ref extendedChartCounter,
                S,
                Xdr,
                A,
                R);
            sheetEntries.Add((cs.Name, sheetId, csRelId, cs.Visibility));
        }
    }

    private static void AppendWorkbookExternalReferences(XElement wbRoot, List<string> externalLinkRelIds)
    {
        if (externalLinkRelIds.Count == 0)
        {
            return;
        }

        var extRefs = new XElement(S + "externalReferences");
        for (int i = 0; i < externalLinkRelIds.Count; i++)
        {
            extRefs.Add(new XElement(S + "externalReference", new XAttribute(R + "id", externalLinkRelIds[i])));
        }
        wbRoot.Add(extRefs);
    }

    private static List<ExcelExternalLinkReadInfo>? BuildInMemoryExternalLinks(WorkbookBuilder workbook)
    {
        if (workbook.ExternalLinks.Count == 0) return null;

        var list = new List<ExcelExternalLinkReadInfo>(workbook.ExternalLinks.Count);
        for (int i = 0; i < workbook.ExternalLinks.Count; i++)
        {
            ExcelExternalLinkOptions opt = workbook.ExternalLinks[i];
            var cachedBySheet = new Dictionary<string, IReadOnlyDictionary<string, SpreadsheetCellData>>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, List<ExcelExternalLinkCellValue>> kvp in opt.CachedCellsBySheet)
            {
                var cellMap = new Dictionary<string, SpreadsheetCellData>(StringComparer.OrdinalIgnoreCase);
                for (int c = 0; c < kvp.Value.Count; c++)
                {
                    (int r, int col) = SpreadsheetReferenceHelper.ParseCellRef(kvp.Value[c].CellRef);
                    SpreadsheetCellData cellData = BuildExternalReadCellData(r, col, kvp.Value[c].Value, workbook.UseDate1904System);
                    cellMap[cellData.Address] = cellData;
                }
                cachedBySheet[kvp.Key] = cellMap;
            }

            list.Add(new ExcelExternalLinkReadInfo
            {
                Index1Based = i + 1,
                TargetPath = opt.TargetPath,
                PartPath = $"xl/externalLinks/externalLink{(i + 1).ToString(CultureInfo.InvariantCulture)}.xml",
                SheetNames = opt.SheetNames,
                CachedSheetCells = cachedBySheet
            });
        }

        return list;
    }

    private static SpreadsheetCellData BuildExternalReadCellData(int row1Based, int col1Based, object? value, bool isDate1904) =>
        value switch
        {
            null => SpreadsheetCellData.Empty(row1Based, col1Based),
            bool b => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Boolean, b ? "TRUE" : "FALSE", boolValue: b, isDate1904: isDate1904),
            int i => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Number, i.ToString(CultureInfo.InvariantCulture), numericValue: i, isDate1904: isDate1904),
            long l => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Number, l.ToString(CultureInfo.InvariantCulture), numericValue: l, isDate1904: isDate1904),
            double d => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Number, d.ToString("G17", CultureInfo.InvariantCulture), numericValue: d, isDate1904: isDate1904),
            float f => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Number, f.ToString("G9", CultureInfo.InvariantCulture), numericValue: f, isDate1904: isDate1904),
            decimal m => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Number, m.ToString(CultureInfo.InvariantCulture), numericValue: (double)m, isDate1904: isDate1904),
            DateTime dt => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Date, dt.ToString("O", CultureInfo.InvariantCulture), numericValue: ExcelDateHelper.ToExcelSerial(dt, isDate1904), dateValue: dt, isDate1904: isDate1904),
            string s when s.Length > 1 && s[0] == '#' && (s[^1] == '!' || s[^1] == '?' || string.Equals(s, "#N/A", StringComparison.OrdinalIgnoreCase))
                => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Error, s, isDate1904: isDate1904),
            _ => new SpreadsheetCellData(row1Based, col1Based, SpreadsheetReadValueType.Text, Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, isDate1904: isDate1904)
        };

    private static void AppendWorkbookExtendedExtLst(
        XElement wbRoot,
        List<WorkbookSlicerCacheRef> slicerCaches,
        List<string> timelineCacheRelIds)
    {
        XElement? extLst = SpreadsheetSparklinesAndSlicersXmlWriter.BuildWorkbookExtLst(
            slicerCaches, timelineCacheRelIds, S, R);
        if (extLst is not null)
        {
            wbRoot.Add(extLst);
        }
    }
}
