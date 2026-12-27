using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Charts;

/// <summary>
/// Builds minimal, ECMA-376 / Office 2021 schema-valid embedded <c>.xlsx</c> workbooks matching a chart's
/// categories and series so PowerPoint and Word "Edit Data" commands work seamlessly with <c>c:externalData</c>.
/// </summary>
public static class ChartEmbeddedWorkbookBuilder
{
    /// <summary>OPC content type for embedded Excel workbooks (<c>.xlsx</c>).</summary>
    public const string EmbeddedWorkbookContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    /// <summary>OPC relationship type linking a chart part to an embedded <c>.xlsx</c> package.</summary>
    public const string EmbeddedPackageRelationshipType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/package";

    private const string RelOfficeDocument =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";
    private const string RelWorksheet =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet";
    private const string RelStyles =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles";
    private const string RelCoreProperties =
        "http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties";
    private const string RelExtendedProperties =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties";

    private const string WorkbookMainContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
    private const string WorksheetContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
    private const string StylesContentType =
        "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml";
    private const string CorePropsContentType =
        "application/vnd.openxmlformats-package.core-properties+xml";
    private const string ExtendedPropsContentType =
        "application/vnd.openxmlformats-officedocument.extended-properties+xml";

    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly byte[] MinimalWorkbookXmlUtf8 =
        "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Sheet1\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>"u8.ToArray();

    private static readonly byte[] MinimalStylesXmlUtf8 =
        "<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts><fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>"u8.ToArray();

    /// <summary>
    /// Emits a valid minimal <c>.xlsx</c> archive containing <c>Sheet1</c> populated with the chart's categories and series.
    /// </summary>
    public static byte[] BuildMinimalXlsx(ChartBuilder chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        return BuildMinimalXlsx(chart.ToModel());
    }

    /// <summary>
    /// Emits a valid minimal <c>.xlsx</c> archive containing <c>Sheet1</c> populated with the chart model's categories and series.
    /// </summary>
    public static byte[] BuildMinimalXlsx(OoxmlChartModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        XDocument sheet1Xml = BuildSheet1Xml(model);
        var pkg = new OpcPackageWriter();

        pkg.AddTrustedUtf8XmlPart("docProps/core.xml", DocumentMetadata.DefaultCorePropertiesUtf8, "/docProps/core.xml", CorePropsContentType);
        pkg.AddTrustedUtf8XmlPart("docProps/app.xml", DocumentMetadata.DefaultAppPropertiesUtf8, "/docProps/app.xml", ExtendedPropsContentType);
        pkg.AddTrustedUtf8XmlPart("xl/workbook.xml", MinimalWorkbookXmlUtf8, "/xl/workbook.xml", WorkbookMainContentType);
        pkg.AddTrustedUtf8XmlPart("xl/styles.xml", MinimalStylesXmlUtf8, "/xl/styles.xml", StylesContentType);
        pkg.AddXmlPart("xl/worksheets/sheet1.xml", sheet1Xml, WorksheetContentType);

        pkg.AddRelationship(string.Empty, RelOfficeDocument, "xl/workbook.xml");
        pkg.AddRelationship(string.Empty, RelCoreProperties, "docProps/core.xml");
        pkg.AddRelationship(string.Empty, RelExtendedProperties, "docProps/app.xml");
        pkg.AddRelationshipWithId("xl/workbook.xml", "rId1", RelWorksheet, "worksheets/sheet1.xml");
        pkg.AddRelationshipWithId("xl/workbook.xml", "rId2", RelStyles, "styles.xml");

        return pkg.ToBytes();
    }

    private static XDocument BuildSheet1Xml(OoxmlChartModel model)
    {
        var allSeries = new List<ChartSeriesModel>(model.Series.Count + model.SecondarySeries.Count);
        allSeries.AddRange(model.Series);
        allSeries.AddRange(model.SecondarySeries);

        var sheetData = new XElement(S + "sheetData");
        int totalCols;
        int totalRows;

        if (model.ChartType == ChartType.Bubble)
        {
            (totalCols, totalRows) = PopulateBubbleSheet(sheetData, allSeries);
        }
        else if (model.ChartType == ChartType.Scatter)
        {
            (totalCols, totalRows) = PopulateScatterSheet(sheetData, model, allSeries);
        }
        else
        {
            (totalCols, totalRows) = PopulateCategorySheet(sheetData, model, allSeries);
        }

        string lastRef = string.Create(CultureInfo.InvariantCulture, $"{ToColumnName(Math.Max(1, totalCols))}{Math.Max(1, totalRows)}");
        var worksheet = new XElement(S + "worksheet",
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XElement(S + "dimension", new XAttribute("ref", $"A1:{lastRef}")),
            new XElement(S + "sheetViews",
                new XElement(S + "sheetView",
                    new XAttribute("tabSelected", "1"),
                    new XAttribute("workbookViewId", "0"))),
            sheetData);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), worksheet);
    }

    private static (int TotalCols, int TotalRows) PopulateCategorySheet(
        XElement sheetData,
        OoxmlChartModel model,
        List<ChartSeriesModel> allSeries)
    {
        int maxPoints = model.Categories.Count;
        for (int i = 0; i < allSeries.Count; i++)
        {
            if (allSeries[i].Values.Count > maxPoints)
            {
                maxPoints = allSeries[i].Values.Count;
            }
        }

        int totalCols = 1 + allSeries.Count;
        var headerRow = new XElement(S + "row", new XAttribute("r", "1"));
        string catHeader = string.IsNullOrWhiteSpace(model.CategoryAxis.Title) ? "Category" : model.CategoryAxis.Title;
        headerRow.Add(CreateInlineStringCell(1, 1, catHeader));

        for (int s = 0; s < allSeries.Count; s++)
        {
            string sName = string.IsNullOrWhiteSpace(allSeries[s].Name)
                ? string.Create(CultureInfo.InvariantCulture, $"Series {s + 1}")
                : allSeries[s].Name;
            headerRow.Add(CreateInlineStringCell(s + 2, 1, sName));
        }

        sheetData.Add(headerRow);

        for (int p = 0; p < maxPoints; p++)
        {
            int rowIndex = p + 2;
            var row = new XElement(S + "row", new XAttribute("r", rowIndex.ToString(CultureInfo.InvariantCulture)));
            string categoryLabel = p < model.Categories.Count
                ? model.Categories[p]
                : string.Create(CultureInfo.InvariantCulture, $"Category {p + 1}");
            row.Add(CreateInlineStringCell(1, rowIndex, categoryLabel));

            for (int s = 0; s < allSeries.Count; s++)
            {
                if (p < allSeries[s].Values.Count)
                {
                    row.Add(CreateNumericCell(s + 2, rowIndex, allSeries[s].Values[p]));
                }
            }

            sheetData.Add(row);
        }

        return (totalCols, 1 + maxPoints);
    }

    private static (int TotalCols, int TotalRows) PopulateScatterSheet(
        XElement sheetData,
        OoxmlChartModel model,
        List<ChartSeriesModel> allSeries)
    {
        int maxPoints = 0;
        for (int i = 0; i < allSeries.Count; i++)
        {
            int len = Math.Max(allSeries[i].Values.Count, allSeries[i].XValues?.Count ?? 0);
            if (len > maxPoints)
            {
                maxPoints = len;
            }
        }

        var headerRow = new XElement(S + "row", new XAttribute("r", "1"));
        int col = 1;
        for (int s = 0; s < allSeries.Count; s++)
        {
            string xHeader = allSeries.Count == 1
                ? (string.IsNullOrWhiteSpace(model.CategoryAxis.Title) ? "X" : model.CategoryAxis.Title)
                : string.Create(CultureInfo.InvariantCulture, $"{allSeries[s].Name} X");
            headerRow.Add(CreateInlineStringCell(col++, 1, xHeader));
            headerRow.Add(CreateInlineStringCell(col++, 1, allSeries[s].Name));
        }

        if (allSeries.Count == 0)
        {
            headerRow.Add(CreateInlineStringCell(1, 1, "X"));
            headerRow.Add(CreateInlineStringCell(2, 1, "Y"));
            col = 3;
        }

        sheetData.Add(headerRow);

        for (int p = 0; p < maxPoints; p++)
        {
            int rowIndex = p + 2;
            var row = new XElement(S + "row", new XAttribute("r", rowIndex.ToString(CultureInfo.InvariantCulture)));
            int c = 1;
            for (int s = 0; s < allSeries.Count; s++)
            {
                ChartSeriesModel ser = allSeries[s];
                if (p < ser.Values.Count)
                {
                    double xVal = ser.XValues is not null && p < ser.XValues.Count ? ser.XValues[p] : (p + 1);
                    row.Add(CreateNumericCell(c, rowIndex, xVal));
                    row.Add(CreateNumericCell(c + 1, rowIndex, ser.Values[p]));
                }

                c += 2;
            }

            sheetData.Add(row);
        }

        return (col - 1, 1 + maxPoints);
    }

    private static (int TotalCols, int TotalRows) PopulateBubbleSheet(
        XElement sheetData,
        List<ChartSeriesModel> allSeries)
    {
        int maxPoints = 0;
        for (int i = 0; i < allSeries.Count; i++)
        {
            if (allSeries[i].Values.Count > maxPoints)
            {
                maxPoints = allSeries[i].Values.Count;
            }
        }

        var headerRow = new XElement(S + "row", new XAttribute("r", "1"));
        int col = 1;
        for (int s = 0; s < allSeries.Count; s++)
        {
            string baseName = string.IsNullOrWhiteSpace(allSeries[s].Name)
                ? string.Create(CultureInfo.InvariantCulture, $"Series {s + 1}")
                : allSeries[s].Name;
            headerRow.Add(CreateInlineStringCell(col++, 1, $"{baseName} X"));
            headerRow.Add(CreateInlineStringCell(col++, 1, $"{baseName} Y"));
            headerRow.Add(CreateInlineStringCell(col++, 1, $"{baseName} Size"));
        }

        if (allSeries.Count == 0)
        {
            headerRow.Add(CreateInlineStringCell(1, 1, "X"));
            headerRow.Add(CreateInlineStringCell(2, 1, "Y"));
            headerRow.Add(CreateInlineStringCell(3, 1, "Size"));
            col = 4;
        }

        sheetData.Add(headerRow);

        for (int p = 0; p < maxPoints; p++)
        {
            int rowIndex = p + 2;
            var row = new XElement(S + "row", new XAttribute("r", rowIndex.ToString(CultureInfo.InvariantCulture)));
            int c = 1;
            for (int s = 0; s < allSeries.Count; s++)
            {
                ChartSeriesModel ser = allSeries[s];
                if (p < ser.Values.Count)
                {
                    double xVal = ser.XValues is not null && p < ser.XValues.Count ? ser.XValues[p] : (p + 1);
                    double sizeVal = ser.BubbleSizes is not null && p < ser.BubbleSizes.Count ? ser.BubbleSizes[p] : 1.0;
                    row.Add(CreateNumericCell(c, rowIndex, xVal));
                    row.Add(CreateNumericCell(c + 1, rowIndex, ser.Values[p]));
                    row.Add(CreateNumericCell(c + 2, rowIndex, sizeVal));
                }

                c += 3;
            }

            sheetData.Add(row);
        }

        return (col - 1, 1 + maxPoints);
    }

    private static XElement CreateInlineStringCell(int oneBasedCol, int oneBasedRow, string value)
    {
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(value);
        var tEl = new XElement(S + "t", clean);
        if (clean.Length > 0 && (char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1])))
        {
            tEl.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
        }

        return new XElement(S + "c",
            new XAttribute("r", BuildCellRef(oneBasedCol, oneBasedRow)),
            new XAttribute("t", "inlineStr"),
            new XElement(S + "is", tEl));
    }

    private static XElement CreateNumericCell(int oneBasedCol, int oneBasedRow, double value)
    {
        double safe = double.IsFinite(value) ? value : 0.0;
        return new XElement(S + "c",
            new XAttribute("r", BuildCellRef(oneBasedCol, oneBasedRow)),
            new XElement(S + "v", safe.ToString("G17", CultureInfo.InvariantCulture)));
    }

    private static string BuildCellRef(int oneBasedCol, int oneBasedRow) =>
        string.Create(CultureInfo.InvariantCulture, $"{ToColumnName(oneBasedCol)}{oneBasedRow}");

    /// <summary>
    /// Converts a 1-based Excel column index (<c>1..16384</c>) to its A1 column letters (<c>A..XFD</c>).
    /// </summary>
    internal static string ToColumnName(int oneBasedCol)
    {
        if (oneBasedCol < 1 || oneBasedCol > 16384)
        {
            throw new ArgumentOutOfRangeException(nameof(oneBasedCol), oneBasedCol, "Column index must be between 1 and 16384.");
        }

        Span<char> chars = stackalloc char[4];
        int pos = chars.Length;
        int n = oneBasedCol;
        while (n > 0)
        {
            n--;
            chars[--pos] = (char)('A' + (n % 26));
            n /= 26;
        }

        return new string(chars[pos..]);
    }
}
