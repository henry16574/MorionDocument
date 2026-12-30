using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Charts;

public static partial class ChartXmlWriter
{
    private static XElement BuildCategoryOrDateAxis(
        string axisId,
        string crossAxisId,
        string axPos,
        ChartAxisOptions options,
        bool deleted)
    {
        if (options.UseDateAxis)
        {
            return BuildDateAxis(axisId, crossAxisId, axPos, options, deleted);
        }

        var catAx = new XElement(C + "catAx",
            new XElement(C + "axId", new XAttribute("val", axisId)),
            BuildScalingElement(options),
            new XElement(C + "delete", new XAttribute("val", deleted ? "1" : "0")),
            new XElement(C + "axPos", new XAttribute("val", axPos)));

        if (!deleted && options.HasMajorGridlines == true)
        {
            catAx.Add(BuildMajorGridlinesElement());
        }

        if (!deleted && !string.IsNullOrWhiteSpace(options.Title))
        {
            catAx.Add(BuildTitleElement(options.Title, fontSizeHundredthPt: 1000, bold: false));
        }

        if (!string.IsNullOrWhiteSpace(options.NumberFormatCode))
        {
            catAx.Add(new XElement(C + "numFmt",
                new XAttribute("formatCode", OoxmlXmlSecurity.StripInvalidXmlChars(options.NumberFormatCode)),
                new XAttribute("sourceLinked", "0")));
        }

        catAx.Add(
            new XElement(C + "majorTickMark", new XAttribute("val", "none")),
            new XElement(C + "minorTickMark", new XAttribute("val", "none")),
            new XElement(C + "tickLblPos", new XAttribute("val", "nextTo")),
            new XElement(C + "crossAx", new XAttribute("val", crossAxisId)),
            new XElement(C + "auto", new XAttribute("val", "1")),
            new XElement(C + "lblAlgn", new XAttribute("val", "ctr")),
            new XElement(C + "lblOffset", new XAttribute("val", "100")));

        return catAx;
    }

    private static XElement BuildDateAxis(
        string axisId,
        string crossAxisId,
        string axPos,
        ChartAxisOptions options,
        bool deleted)
    {
        string formatCode = string.IsNullOrWhiteSpace(options.NumberFormatCode)
            ? "yyyy-mm-dd"
            : OoxmlXmlSecurity.StripInvalidXmlChars(options.NumberFormatCode);

        var dateAx = new XElement(C + "dateAx",
            new XElement(C + "axId", new XAttribute("val", axisId)),
            BuildScalingElement(options),
            new XElement(C + "delete", new XAttribute("val", deleted ? "1" : "0")),
            new XElement(C + "axPos", new XAttribute("val", axPos)));

        if (!deleted && options.HasMajorGridlines == true)
        {
            dateAx.Add(BuildMajorGridlinesElement());
        }

        if (!deleted && !string.IsNullOrWhiteSpace(options.Title))
        {
            dateAx.Add(BuildTitleElement(options.Title, fontSizeHundredthPt: 1000, bold: false));
        }

        dateAx.Add(
            new XElement(C + "numFmt",
                new XAttribute("formatCode", formatCode),
                new XAttribute("sourceLinked", "0")),
            new XElement(C + "majorTickMark", new XAttribute("val", "none")),
            new XElement(C + "minorTickMark", new XAttribute("val", "none")),
            new XElement(C + "tickLblPos", new XAttribute("val", "nextTo")),
            new XElement(C + "crossAx", new XAttribute("val", crossAxisId)),
            new XElement(C + "auto", new XAttribute("val", "1")),
            new XElement(C + "lblOffset", new XAttribute("val", "100")),
            new XElement(C + "baseTimeUnit", new XAttribute("val", "days")));

        if (options.MajorUnit.HasValue)
        {
            dateAx.Add(
                new XElement(C + "majorUnit", new XAttribute("val", options.MajorUnit.Value.ToString("G17", CultureInfo.InvariantCulture))),
                new XElement(C + "majorTimeUnit", new XAttribute("val", "days")));
        }

        return dateAx;
    }

    private static XElement BuildValueAxis(
        string axisId,
        string crossAxisId,
        string axPos,
        ChartAxisOptions options,
        bool includeGridlines,
        string defaultFormatCode,
        string? crosses)
    {
        var valAx = new XElement(C + "valAx",
            new XElement(C + "axId", new XAttribute("val", axisId)),
            BuildScalingElement(options),
            new XElement(C + "delete", new XAttribute("val", "0")),
            new XElement(C + "axPos", new XAttribute("val", axPos)));

        bool emitGridlines = options.HasMajorGridlines ?? includeGridlines;
        if (emitGridlines)
        {
            valAx.Add(BuildMajorGridlinesElement());
        }

        if (!string.IsNullOrWhiteSpace(options.Title))
        {
            valAx.Add(BuildTitleElement(options.Title, fontSizeHundredthPt: 1000, bold: false));
        }

        string formatCode = string.IsNullOrWhiteSpace(options.NumberFormatCode)
            ? defaultFormatCode
            : OoxmlXmlSecurity.StripInvalidXmlChars(options.NumberFormatCode);

        valAx.Add(
            new XElement(C + "numFmt",
                new XAttribute("formatCode", formatCode),
                new XAttribute("sourceLinked", "0")),
            new XElement(C + "majorTickMark", new XAttribute("val", "none")),
            new XElement(C + "minorTickMark", new XAttribute("val", "none")),
            new XElement(C + "tickLblPos", new XAttribute("val", "nextTo")),
            new XElement(C + "crossAx", new XAttribute("val", crossAxisId)));

        if (!string.IsNullOrEmpty(crosses))
        {
            valAx.Add(new XElement(C + "crosses", new XAttribute("val", crosses)));
        }

        valAx.Add(new XElement(C + "crossBetween", new XAttribute("val", "between")));

        if (options.MajorUnit.HasValue)
        {
            valAx.Add(new XElement(C + "majorUnit",
                new XAttribute("val", options.MajorUnit.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        return valAx;
    }

    private static XElement BuildMajorGridlinesElement() =>
        new(C + "majorGridlines",
            new XElement(C + "spPr",
                new XElement(A + "ln",
                    new XAttribute("w", "9525"),
                    new XElement(A + "solidFill",
                        new XElement(A + "srgbClr", new XAttribute("val", DocumentFluentPalette.StrokeSubtle))))));

    private static XElement BuildScalingElement(ChartAxisOptions options)
    {
        // ECMA-376 CT_Scaling strict sequence: logBase?, orientation?, max?, min?
        var scaling = new XElement(C + "scaling");
        if (options.LogBase.HasValue)
        {
            scaling.Add(new XElement(C + "logBase",
                new XAttribute("val", options.LogBase.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        scaling.Add(new XElement(C + "orientation", new XAttribute("val", "minMax")));

        if (options.AxisMax.HasValue)
        {
            scaling.Add(new XElement(C + "max",
                new XAttribute("val", options.AxisMax.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        if (options.AxisMin.HasValue)
        {
            scaling.Add(new XElement(C + "min",
                new XAttribute("val", options.AxisMin.Value.ToString("G17", CultureInfo.InvariantCulture))));
        }

        return scaling;
    }

    private static XElement BuildCartesianSeriesShapeProps(ChartType kind, string color) => kind switch
    {
        ChartType.Line => BuildLineStrokeShapeProps(color),
        ChartType.Area => new XElement(C + "spPr",
            new XElement(A + "solidFill",
                new XElement(A + "srgbClr",
                    new XAttribute("val", color),
                    new XElement(A + "alpha", new XAttribute("val", "75000")))),
            new XElement(A + "ln",
                new XAttribute("w", "19050"),
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", color))))),
        _ => new XElement(C + "spPr",
            new XElement(A + "solidFill",
                new XElement(A + "srgbClr", new XAttribute("val", color))),
            new XElement(A + "ln",
                new XElement(A + "noFill")))
    };

    private static XElement BuildLineStrokeShapeProps(string color) =>
        new(C + "spPr",
            new XElement(A + "ln",
                new XAttribute("w", "28575"),
                new XAttribute("cap", "rnd"),
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", color))),
                new XElement(A + "round")));

    private static XElement BuildBubbleSeriesShapeProps(string color) =>
        new(C + "spPr",
            new XElement(A + "solidFill",
                new XElement(A + "srgbClr",
                    new XAttribute("val", color),
                    new XElement(A + "alpha", new XAttribute("val", "70000")))),
            new XElement(A + "ln",
                new XAttribute("w", "12700"),
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", color)))));

    private static XElement BuildLineMarker(string color) =>
        new(C + "marker",
            new XElement(C + "symbol", new XAttribute("val", "circle")),
            new XElement(C + "size", new XAttribute("val", "5")),
            new XElement(C + "spPr",
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", color))),
                new XElement(A + "ln",
                    new XAttribute("w", "9525"),
                    new XElement(A + "solidFill",
                        new XElement(A + "srgbClr", new XAttribute("val", DocumentFluentPalette.SurfaceCard))))));

    private static XElement BuildStockCloseMarker(string color) =>
        new(C + "marker",
            new XElement(C + "symbol", new XAttribute("val", "dash")),
            new XElement(C + "size", new XAttribute("val", "6")),
            new XElement(C + "spPr",
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", color))),
                new XElement(A + "ln",
                    new XAttribute("w", "12700"),
                    new XElement(A + "solidFill",
                        new XElement(A + "srgbClr", new XAttribute("val", color))))));

    private static XElement BuildNoMarker() =>
        new(C + "marker",
            new XElement(C + "symbol", new XAttribute("val", "none")));

    private static XElement BuildSeriesTx(ChartSeriesModel series)
    {
        string safeName = OoxmlXmlSecurity.StripInvalidXmlChars(series.Name);
        if (series.NameFormulaRef is not null)
        {
            return new XElement(C + "tx",
                new XElement(C + "strRef",
                    new XElement(C + "f", OoxmlXmlSecurity.StripInvalidXmlChars(series.NameFormulaRef)),
                    new XElement(C + "strCache",
                        new XElement(C + "ptCount", new XAttribute("val", "1")),
                        new XElement(C + "pt",
                            new XAttribute("idx", "0"),
                            new XElement(C + "v", safeName)))));
        }

        return new XElement(C + "tx",
            new XElement(C + "v", safeName));
    }

    private static XElement? BuildCategoriesElement(OoxmlChartModel model)
    {
        IReadOnlyList<string> items = model.Categories;
        if (model.CategoryFormulaRef is null && items.Count == 0)
        {
            return null;
        }

        if (model.CategoryFormulaRef is not null)
        {
            var strRef = new XElement(C + "strRef",
                new XElement(C + "f", OoxmlXmlSecurity.StripInvalidXmlChars(model.CategoryFormulaRef)));

            if (items.Count > 0)
            {
                strRef.Add(BuildStringPointsContainer("strCache", items));
            }

            return new XElement(C + "cat", strRef);
        }

        return new XElement(C + "cat", BuildStringPointsContainer("strLit", items));
    }

    private static XElement BuildValuesElement(ChartSeriesModel series) =>
        BuildNumericDataSourceElement("val", series.Values, series.ValuesFormulaRef);

    private static XElement BuildXValuesElement(OoxmlChartModel model, ChartSeriesModel series)
    {
        IReadOnlyList<double> xValues = ResolveNumericXValues(model, series);
        return BuildNumericDataSourceElement("xVal", xValues, series.XValuesFormulaRef ?? model.CategoryFormulaRef);
    }

    private static XElement BuildBubbleSizeElement(ChartSeriesModel series)
    {
        IReadOnlyList<double> sizes;
        if (series.BubbleSizes is { Count: > 0 } explicitSizes)
        {
            sizes = explicitSizes;
        }
        else
        {
            var defaults = new double[series.Values.Count];
            Array.Fill(defaults, 1.0);
            sizes = defaults;
        }

        return BuildNumericDataSourceElement("bubbleSize", sizes, series.BubbleSizesFormulaRef);
    }

    private static IReadOnlyList<double> ResolveNumericXValues(OoxmlChartModel model, ChartSeriesModel series)
    {
        if (series.XValues is { Count: > 0 } explicitX)
        {
            return explicitX;
        }

        int count = series.Values.Count;
        var resolved = new double[count];
        for (int i = 0; i < count; i++)
        {
            if (i < model.Categories.Count &&
                double.TryParse(model.Categories[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                double.IsFinite(parsed))
            {
                resolved[i] = parsed;
            }
            else
            {
                resolved[i] = i + 1;
            }
        }

        return resolved;
    }

    private static XElement BuildNumericDataSourceElement(
        string elementName,
        IReadOnlyList<double> values,
        string? formulaRef)
    {
        if (formulaRef is not null)
        {
            var numRef = new XElement(C + "numRef",
                new XElement(C + "f", OoxmlXmlSecurity.StripInvalidXmlChars(formulaRef)));

            if (values.Count > 0)
            {
                numRef.Add(BuildNumberPointsContainer("numCache", values));
            }

            return new XElement(C + elementName, numRef);
        }

        return new XElement(C + elementName, BuildNumberPointsContainer("numLit", values));
    }

    private static XElement BuildStringPointsContainer(string containerName, IReadOnlyList<string> items)
    {
        var container = new XElement(C + containerName,
            new XElement(C + "ptCount", new XAttribute("val", items.Count.ToString(CultureInfo.InvariantCulture))));

        for (int i = 0; i < items.Count; i++)
        {
            container.Add(new XElement(C + "pt",
                new XAttribute("idx", i.ToString(CultureInfo.InvariantCulture)),
                new XElement(C + "v", OoxmlXmlSecurity.StripInvalidXmlChars(items[i]))));
        }

        return container;
    }

    private static XElement BuildNumberPointsContainer(string containerName, IReadOnlyList<double> values)
    {
        var container = new XElement(C + containerName,
            new XElement(C + "formatCode", "General"),
            new XElement(C + "ptCount", new XAttribute("val", values.Count.ToString(CultureInfo.InvariantCulture))));

        for (int i = 0; i < values.Count; i++)
        {
            container.Add(new XElement(C + "pt",
                new XAttribute("idx", i.ToString(CultureInfo.InvariantCulture)),
                new XElement(C + "v", values[i].ToString(CultureInfo.InvariantCulture))));
        }

        return container;
    }

    private static XElement BuildTitleElement(string titleText, int fontSizeHundredthPt, bool bold)
    {
        string sz = fontSizeHundredthPt.ToString(CultureInfo.InvariantCulture);
        string colorHex = bold ? DocumentFluentPalette.TextPrimary : DocumentFluentPalette.TextSecondary;

        var rich = new XElement(C + "rich",
            new XElement(A + "bodyPr"),
            new XElement(A + "lstStyle"));

        string safeTitle = OoxmlXmlSecurity.StripInvalidXmlChars(titleText);
        string[] lines = safeTitle.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        foreach (string line in lines)
        {
            var rPr = new XElement(A + "rPr",
                new XAttribute("lang", "en-US"),
                new XAttribute("sz", sz));
            if (bold)
            {
                rPr.Add(new XAttribute("b", "1"));
            }

            rPr.Add(
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", colorHex))),
                new XElement(A + "latin", new XAttribute("typeface", DefaultLatinFont)),
                new XElement(A + "ea", new XAttribute("typeface", DefaultEastAsiaFont)),
                new XElement(A + "cs", new XAttribute("typeface", DefaultLatinFont)));

            rich.Add(new XElement(A + "p",
                new XElement(A + "pPr", new XAttribute("algn", "ctr")),
                new XElement(A + "r", rPr, new XElement(A + "t", line)),
                new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"), new XAttribute("sz", sz))));
        }

        return new XElement(C + "title",
            new XElement(C + "tx", rich),
            new XElement(C + "overlay", new XAttribute("val", "0")));
    }
}
