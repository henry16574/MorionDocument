using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Charts;

/// <summary>
/// Pure-BCL reader that parses Office 2016+ DrawingML Extended Chart (<c>cx:chartSpace</c>) XML documents
/// into a structured <see cref="ExtendedChartReadData"/> model.
/// </summary>
public static class ExtendedChartXmlReader
{
    /// <summary>
    /// Reads a DrawingML Extended Chart (<c>cx:chartSpace</c>) from UTF-8 XML bytes.
    /// </summary>
    /// <param name="xmlUtf8">The UTF-8 encoded <c>cx:chartSpace</c> XML bytes.</param>
    /// <returns>The parsed <see cref="ExtendedChartReadData"/>.</returns>
    /// <exception cref="InvalidDataException">Thrown when the payload is empty or malformed.</exception>
    public static ExtendedChartReadData Read(ReadOnlySpan<byte> xmlUtf8)
    {
        if (xmlUtf8.IsEmpty)
        {
            throw new InvalidDataException("Extended chart XML payload cannot be empty.");
        }

        using var ms = new MemoryStream(xmlUtf8.ToArray(), writable: false);
        return Read(OoxmlXmlSecurity.LoadSecureXDocument(ms));
    }

    /// <summary>
    /// Reads a DrawingML Extended Chart (<c>cx:chartSpace</c>) from an <see cref="XDocument"/>.
    /// </summary>
    /// <param name="chartExDoc">The loaded <c>cx:chartSpace</c> XML document.</param>
    /// <returns>The parsed <see cref="ExtendedChartReadData"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="chartExDoc"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">
    /// Thrown when required <c>cx:chartSpace</c> elements are missing or the <c>layoutId</c> is unrecognized.
    /// </exception>
    public static ExtendedChartReadData Read(XDocument chartExDoc)
    {
        ArgumentNullException.ThrowIfNull(chartExDoc);
        XElement root = chartExDoc.Root
            ?? throw new InvalidDataException("Extended chart XML document is missing a root element.");

        if (!string.Equals(root.Name.LocalName, "chartSpace", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Expected <chartSpace> root element, but found <{root.Name.LocalName}>.");
        }

        XElement chartEl = Child(root, "chart")
            ?? throw new InvalidDataException("<chartSpace> is missing required <chart> element.");
        XElement plotAreaEl = Child(chartEl, "plotArea")
            ?? throw new InvalidDataException("<chart> is missing required <plotArea> element.");
        XElement plotRegionEl = Child(plotAreaEl, "plotAreaRegion")
            ?? throw new InvalidDataException("<plotArea> is missing required <plotAreaRegion> element.");

        Dictionary<uint, ParsedChartDataBlock> dataBlocks = ParseChartDataBlocks(Child(root, "chartData"));
        string? title = ExtractTextElement(Child(Child(chartEl, "title"), "tx"));
        bool hasLegend = Child(chartEl, "legend") is not null;

        var seriesList = new List<ExtendedChartSeries>();
        ExtendedChartType? detectedType = null;

        foreach (XElement seriesEl in Children(plotRegionEl, "series"))
        {
            string? layoutId = (string?)seriesEl.Attribute("layoutId");
            ExtendedChartType seriesType = ParseLayoutId(layoutId);
            detectedType ??= seriesType;

            string seriesName = ExtractTextElement(Child(seriesEl, "tx")) ?? string.Empty;

            IReadOnlyList<string> categories = [];
            IReadOnlyList<double> values = [];

            XElement? dataIdEl = Child(seriesEl, "dataId");
            if (dataIdEl is not null &&
                uint.TryParse((string?)dataIdEl.Attribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint dataId) &&
                dataBlocks.TryGetValue(dataId, out ParsedChartDataBlock block))
            {
                categories = block.Categories;
                values = block.Values;
            }

            List<int>? subtotals = ParseSubtotalIndices(Child(seriesEl, "layoutPr"));

            seriesList.Add(new ExtendedChartSeries
            {
                Name = seriesName,
                Categories = categories,
                Values = values,
                SubtotalIndices = subtotals
            });
        }

        if (!detectedType.HasValue)
        {
            throw new InvalidDataException("<plotAreaRegion> does not contain any <series> element.");
        }

        return new ExtendedChartReadData(
            detectedType.Value,
            title,
            hasLegend,
            seriesList);
    }

    private static ExtendedChartType ParseLayoutId(string? layoutId) => layoutId switch
    {
        "waterfall" => ExtendedChartType.Waterfall,
        "treemap" => ExtendedChartType.Treemap,
        "sunburst" => ExtendedChartType.Sunburst,
        "clusteredColumn" => ExtendedChartType.Histogram,
        "boxWhisker" => ExtendedChartType.BoxWhisker,
        "funnel" => ExtendedChartType.Funnel,
        _ => throw new InvalidDataException($"Unsupported or missing extended chart layoutId '{layoutId ?? string.Empty}'.")
    };

    private static Dictionary<uint, ParsedChartDataBlock> ParseChartDataBlocks(XElement? chartDataEl)
    {
        var map = new Dictionary<uint, ParsedChartDataBlock>();
        if (chartDataEl is null)
        {
            return map;
        }

        foreach (XElement dataEl in Children(chartDataEl, "data"))
        {
            if (!uint.TryParse((string?)dataEl.Attribute("id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint id))
            {
                continue;
            }

            List<string> categories = ParseStringDimension(dataEl, "cat");
            List<double> values = ParseNumericDimension(dataEl, "val");
            map[id] = new ParsedChartDataBlock(categories, values);
        }

        return map;
    }

    private static List<string> ParseStringDimension(XElement dataEl, string expectedType)
    {
        foreach (XElement dim in Children(dataEl, "strDim"))
        {
            if (!string.Equals((string?)dim.Attribute("type"), expectedType, StringComparison.Ordinal))
            {
                continue;
            }

            XElement? lvl = Child(dim, "lvl");
            if (lvl is null)
            {
                return [];
            }

            var indexed = new List<(uint Index, string Value)>();
            uint fallbackIdx = 0;
            foreach (XElement pt in Children(lvl, "pt"))
            {
                uint idx = uint.TryParse((string?)pt.Attribute("idx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsed)
                    ? parsed
                    : fallbackIdx;
                indexed.Add((idx, pt.Value));
                fallbackIdx++;
            }

            indexed.Sort(static (a, b) => a.Index.CompareTo(b.Index));
            var result = new List<string>(indexed.Count);
            for (int i = 0; i < indexed.Count; i++)
            {
                result.Add(indexed[i].Value);
            }

            return result;
        }

        return [];
    }

    private static List<double> ParseNumericDimension(XElement dataEl, string expectedType)
    {
        foreach (XElement dim in Children(dataEl, "numDim"))
        {
            if (!string.Equals((string?)dim.Attribute("type"), expectedType, StringComparison.Ordinal))
            {
                continue;
            }

            XElement? lvl = Child(dim, "lvl");
            if (lvl is null)
            {
                return [];
            }

            var indexed = new List<(uint Index, double Value)>();
            uint fallbackIdx = 0;
            foreach (XElement pt in Children(lvl, "pt"))
            {
                if (!double.TryParse(pt.Value, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out double val) || !double.IsFinite(val))
                {
                    continue;
                }

                uint idx = uint.TryParse((string?)pt.Attribute("idx"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsed)
                    ? parsed
                    : fallbackIdx;
                indexed.Add((idx, val));
                fallbackIdx++;
            }

            indexed.Sort(static (a, b) => a.Index.CompareTo(b.Index));
            var result = new List<double>(indexed.Count);
            for (int i = 0; i < indexed.Count; i++)
            {
                result.Add(indexed[i].Value);
            }

            return result;
        }

        return [];
    }

    private static List<int>? ParseSubtotalIndices(XElement? layoutPr)
    {
        XElement? subtotalsEl = Child(layoutPr, "subtotals");
        if (subtotalsEl is null)
        {
            return null;
        }

        var indices = new List<int>();
        foreach (XElement idxEl in Children(subtotalsEl, "idx"))
        {
            if (int.TryParse((string?)idxEl.Attribute("val"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) && idx >= 0)
            {
                indices.Add(idx);
            }
        }

        return indices.Count > 0 ? indices : null;
    }

    private static string? ExtractTextElement(XElement? txEl)
    {
        if (txEl is null)
        {
            return null;
        }

        XElement? vEl = Child(Child(txEl, "txData"), "v");
        if (vEl is not null)
        {
            return vEl.Value;
        }

        XElement? richEl = Child(txEl, "rich");
        if (richEl is null)
        {
            return null;
        }

        var sb = new StringBuilder();
        bool firstParagraph = true;
        foreach (XElement pEl in Children(richEl, "p"))
        {
            if (!firstParagraph)
            {
                sb.Append('\n');
            }

            firstParagraph = false;
            foreach (XElement child in pEl.Elements())
            {
                if (string.Equals(child.Name.LocalName, "r", StringComparison.Ordinal) ||
                    string.Equals(child.Name.LocalName, "fld", StringComparison.Ordinal))
                {
                    XElement? tEl = Child(child, "t");
                    if (tEl is not null)
                    {
                        sb.Append(tEl.Value);
                    }
                }
                else if (string.Equals(child.Name.LocalName, "br", StringComparison.Ordinal))
                {
                    sb.Append('\n');
                }
            }
        }

        return sb.Length > 0 ? sb.ToString() : null;
    }

    private static XElement? Child(XElement? parent, string localName)
    {
        if (parent is null)
        {
            return null;
        }

        foreach (XElement el in parent.Elements())
        {
            if (string.Equals(el.Name.LocalName, localName, StringComparison.Ordinal))
            {
                return el;
            }
        }

        return null;
    }

    private static List<XElement> Children(XElement? parent, string localName)
    {
        var list = new List<XElement>();
        if (parent is null)
        {
            return list;
        }

        foreach (XElement el in parent.Elements())
        {
            if (string.Equals(el.Name.LocalName, localName, StringComparison.Ordinal))
            {
                list.Add(el);
            }
        }

        return list;
    }

    private readonly record struct ParsedChartDataBlock(
        List<string> Categories,
        List<double> Values);
}
