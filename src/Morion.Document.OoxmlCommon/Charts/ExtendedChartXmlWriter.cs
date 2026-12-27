using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Charts;

/// <summary>
/// Pure-BCL serializer for Office 2016+ DrawingML Extended Charts (<c>cx:chartSpace</c>),
/// supporting Waterfall, Treemap, Sunburst, Histogram, Box &amp; Whisker, and Funnel charts.
/// </summary>
public static class ExtendedChartXmlWriter
{
    /// <summary>XML namespace URI for DrawingML Extended Charts (<c>cx:</c>).</summary>
    public const string ChartExNamespace = "http://schemas.microsoft.com/office/drawing/2014/chartex";

    /// <summary>OPC content type for DrawingML Extended Chart parts (<c>chartEx*.xml</c>).</summary>
    public const string ChartExContentType = "application/vnd.ms-office.chartex+xml";

    /// <summary>OPC relationship type linking a drawing or worksheet to an Extended Chart part.</summary>
    public const string ChartExRelType = "http://schemas.microsoft.com/office/2014/relationships/chartEx";

    private static readonly XNamespace Cx = ChartExNamespace;
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private const string CategoryAxisId = "1001";
    private const string ValueAxisId = "1002";

    /// <summary>
    /// Serializes an <see cref="ExtendedChartModel"/> into a valid Microsoft 365 <c>cx:chartSpace</c> XML string.
    /// </summary>
    /// <param name="model">The extended chart model describing chart type, title, legend, labels, and series.</param>
    /// <returns>A UTF-8 XML document string containing the <c>cx:chartSpace</c> root element.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="model"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <see cref="ExtendedChartModel.ChartType"/> is undefined, any value is non-finite,
    /// or any subtotal index is negative.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <see cref="ExtendedChartModel.Series"/> is empty or contains a <see langword="null"/> entry.
    /// </exception>
    public static string BuildChartExXml(ExtendedChartModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateModel(model);

        bool usesCartesianAxes = UsesCartesianAxes(model.ChartType);

        var root = new XElement(Cx + "chartSpace",
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "cx", Cx.NamespaceName),
            BuildChartDataElement(model),
            BuildChartElement(model, usesCartesianAxes));

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
        return SerializeXmlDocument(doc);
    }

    private static void ValidateModel(ExtendedChartModel model)
    {
        if (!Enum.IsDefined(model.ChartType))
        {
            throw new ArgumentOutOfRangeException(nameof(model), model.ChartType, "Unsupported extended chart type.");
        }

        if (model.Series.Count == 0)
        {
            throw new ArgumentException("Extended chart model must contain at least one series.", nameof(model));
        }

        for (int s = 0; s < model.Series.Count; s++)
        {
            ExtendedChartSeries? series = model.Series[s];
            if (series is null)
            {
                throw new ArgumentException(
                    string.Create(CultureInfo.InvariantCulture, $"Extended chart series at index {s} cannot be null."),
                    nameof(model));
            }

            IReadOnlyList<double> values = series.Values ?? [];
            for (int v = 0; v < values.Count; v++)
            {
                if (!double.IsFinite(values[v]))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(model),
                        values[v],
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Series {s} value at index {v} must be a finite number."));
                }
            }

            if (series.SubtotalIndices is not null)
            {
                for (int idx = 0; idx < series.SubtotalIndices.Count; idx++)
                {
                    int pointIndex = series.SubtotalIndices[idx];
                    if (pointIndex < 0)
                    {
                        throw new ArgumentOutOfRangeException(
                            nameof(model),
                            pointIndex,
                            string.Create(
                                CultureInfo.InvariantCulture,
                                $"Series {s} subtotal index cannot be negative."));
                    }
                }
            }
        }
    }

    private static XElement BuildChartDataElement(ExtendedChartModel model)
    {
        var chartData = new XElement(Cx + "chartData");

        for (int i = 0; i < model.Series.Count; i++)
        {
            ExtendedChartSeries series = model.Series[i];
            var dataEl = new XElement(Cx + "data",
                new XAttribute("id", i.ToString(CultureInfo.InvariantCulture)));

            IReadOnlyList<string> categories = series.Categories ?? [];
            if (categories.Count > 0)
            {
                var catLvl = new XElement(Cx + "lvl",
                    new XAttribute("ptCount", categories.Count.ToString(CultureInfo.InvariantCulture)));
                for (int c = 0; c < categories.Count; c++)
                {
                    string safeCat = OoxmlXmlSecurity.StripInvalidXmlChars(categories[c]);
                    catLvl.Add(new XElement(Cx + "pt",
                        new XAttribute("idx", c.ToString(CultureInfo.InvariantCulture)),
                        safeCat));
                }

                dataEl.Add(new XElement(Cx + "strDim",
                    new XAttribute("type", "cat"),
                    catLvl));
            }

            IReadOnlyList<double> values = series.Values ?? [];
            var valLvl = new XElement(Cx + "lvl",
                new XAttribute("ptCount", values.Count.ToString(CultureInfo.InvariantCulture)));
            for (int v = 0; v < values.Count; v++)
            {
                valLvl.Add(new XElement(Cx + "pt",
                    new XAttribute("idx", v.ToString(CultureInfo.InvariantCulture)),
                    values[v].ToString("G17", CultureInfo.InvariantCulture)));
            }

            dataEl.Add(new XElement(Cx + "numDim",
                new XAttribute("type", "val"),
                valLvl));

            chartData.Add(dataEl);
        }

        return chartData;
    }

    private static XElement BuildChartElement(ExtendedChartModel model, bool usesCartesianAxes)
    {
        var chartEl = new XElement(Cx + "chart");

        if (!string.IsNullOrWhiteSpace(model.Title))
        {
            string safeTitle = OoxmlXmlSecurity.StripInvalidXmlChars(model.Title);
            chartEl.Add(new XElement(Cx + "title",
                new XAttribute("pos", "t"),
                new XAttribute("align", "ctr"),
                new XAttribute("overlay", "0"),
                new XElement(Cx + "tx",
                    new XElement(Cx + "txData",
                        new XElement(Cx + "v", safeTitle)))));
        }

        chartEl.Add(BuildPlotAreaElement(model, usesCartesianAxes));

        if (model.ShowLegend)
        {
            chartEl.Add(new XElement(Cx + "legend",
                new XAttribute("pos", "b"),
                new XAttribute("align", "ctr"),
                new XAttribute("overlay", "0")));
        }

        return chartEl;
    }

    private static XElement BuildPlotAreaElement(ExtendedChartModel model, bool usesCartesianAxes)
    {
        var region = new XElement(Cx + "plotAreaRegion");
        string layoutId = ResolveLayoutId(model.ChartType);

        for (int i = 0; i < model.Series.Count; i++)
        {
            region.Add(BuildSeriesElement(model, model.Series[i], i, layoutId, usesCartesianAxes));
        }

        var plotArea = new XElement(Cx + "plotArea", region);

        if (usesCartesianAxes)
        {
            string gapWidth = model.ChartType switch
            {
                ExtendedChartType.Histogram => "0",
                ExtendedChartType.Funnel => "0.1",
                _ => "0.5"
            };

            plotArea.Add(new XElement(Cx + "axis",
                new XAttribute("id", CategoryAxisId),
                new XElement(Cx + "catScaling", new XAttribute("gapWidth", gapWidth)),
                new XElement(Cx + "tickLabels")));

            var valueAxis = new XElement(Cx + "axis",
                new XAttribute("id", ValueAxisId),
                new XElement(Cx + "valScaling"));

            if (model.ChartType != ExtendedChartType.Funnel)
            {
                valueAxis.Add(new XElement(Cx + "majorGridlines"));
            }

            valueAxis.Add(new XElement(Cx + "tickLabels"));
            plotArea.Add(valueAxis);
        }

        return plotArea;
    }

    private static XElement BuildSeriesElement(
        ExtendedChartModel model,
        ExtendedChartSeries series,
        int index,
        string layoutId,
        bool usesCartesianAxes)
    {
        var seriesEl = new XElement(Cx + "series",
            new XAttribute("layoutId", layoutId));

        if (!string.IsNullOrEmpty(series.Name))
        {
            string safeName = OoxmlXmlSecurity.StripInvalidXmlChars(series.Name);
            seriesEl.Add(new XElement(Cx + "tx",
                new XElement(Cx + "txData",
                    new XElement(Cx + "v", safeName))));
        }

        if (model.ShowDataLabels)
        {
            var dataLabels = new XElement(Cx + "dataLabels");
            if (usesCartesianAxes)
            {
                dataLabels.Add(new XAttribute("pos", "outEnd"));
                dataLabels.Add(new XElement(Cx + "visibility",
                    new XAttribute("seriesName", "0"),
                    new XAttribute("categoryName", "0"),
                    new XAttribute("value", "1")));
            }
            else
            {
                dataLabels.Add(new XElement(Cx + "visibility",
                    new XAttribute("seriesName", "0"),
                    new XAttribute("categoryName", "1"),
                    new XAttribute("value", "1")));
            }

            seriesEl.Add(dataLabels);
        }

        seriesEl.Add(new XElement(Cx + "dataId",
            new XAttribute("val", index.ToString(CultureInfo.InvariantCulture))));

        seriesEl.Add(BuildLayoutPropertiesElement(model.ChartType, series));

        if (usesCartesianAxes)
        {
            seriesEl.Add(new XElement(Cx + "axisId", CategoryAxisId));
            seriesEl.Add(new XElement(Cx + "axisId", ValueAxisId));
        }

        return seriesEl;
    }

    private static XElement BuildLayoutPropertiesElement(ExtendedChartType chartType, ExtendedChartSeries series)
    {
        var layoutPr = new XElement(Cx + "layoutPr");

        switch (chartType)
        {
            case ExtendedChartType.Waterfall:
                layoutPr.Add(new XElement(Cx + "visibility",
                    new XAttribute("connectorLines", "1")));
                if (series.SubtotalIndices is { Count: > 0 })
                {
                    var subtotals = new XElement(Cx + "subtotals");
                    for (int i = 0; i < series.SubtotalIndices.Count; i++)
                    {
                        subtotals.Add(new XElement(Cx + "idx",
                            new XAttribute("val", series.SubtotalIndices[i].ToString(CultureInfo.InvariantCulture))));
                    }

                    layoutPr.Add(subtotals);
                }
                break;

            case ExtendedChartType.Treemap:
                layoutPr.Add(new XElement(Cx + "parentLabelLayout",
                    new XAttribute("val", "banner")));
                break;

            case ExtendedChartType.Histogram:
                layoutPr.Add(new XElement(Cx + "binning",
                    new XAttribute("intervalClosed", "l")));
                break;

            case ExtendedChartType.BoxWhisker:
                layoutPr.Add(new XElement(Cx + "visibility",
                    new XAttribute("meanLine", "0"),
                    new XAttribute("meanMarker", "1"),
                    new XAttribute("nonoutliers", "0"),
                    new XAttribute("outliers", "1")));
                layoutPr.Add(new XElement(Cx + "statistics",
                    new XAttribute("quartileMethod", "exclusive")));
                break;

            case ExtendedChartType.Sunburst:
            case ExtendedChartType.Funnel:
                break;
        }

        return layoutPr;
    }

    private static string ResolveLayoutId(ExtendedChartType chartType) => chartType switch
    {
        ExtendedChartType.Waterfall => "waterfall",
        ExtendedChartType.Treemap => "treemap",
        ExtendedChartType.Sunburst => "sunburst",
        ExtendedChartType.Histogram => "clusteredColumn",
        ExtendedChartType.BoxWhisker => "boxWhisker",
        ExtendedChartType.Funnel => "funnel",
        _ => throw new ArgumentOutOfRangeException(nameof(chartType), chartType, "Unsupported extended chart type.")
    };

    private static bool UsesCartesianAxes(ExtendedChartType chartType) => chartType switch
    {
        ExtendedChartType.Treemap or ExtendedChartType.Sunburst => false,
        _ => true
    };

    private static string SerializeXmlDocument(XDocument doc)
    {
        using var ms = new MemoryStream(capacity: 2048);
        var settings = new XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false
        };

        using (var writer = XmlWriter.Create(ms, settings))
        {
            doc.Save(writer);
        }

        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }
}
