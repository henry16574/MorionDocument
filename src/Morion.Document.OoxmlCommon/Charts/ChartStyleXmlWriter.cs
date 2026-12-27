using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Charts;

/// <summary>
/// Pure-BCL XML writer for companion DrawingML chart parts:
/// <c>ChartStylePart</c> (<c>cs:chartStyle</c>), <c>ChartColorStylePart</c> (<c>cs:colorStyle</c>),
/// and <c>ChartDrawingPart</c> (<c>c:userShapes</c> with <c>cdr:relSizeAnchor</c>/<c>cdr:sp</c>).
/// </summary>
public static class ChartStyleXmlWriter
{
    /// <summary>XML namespace URI for Office 2013+ chart style and color style parts (<c>cs:*</c>).</summary>
    public const string ChartStyleNamespace =
        "http://schemas.microsoft.com/office/drawing/2012/chartStyle";

    /// <summary>XML namespace URI for DrawingML chart user-shape drawings (<c>cdr:*</c>).</summary>
    public const string ChartDrawingNamespace =
        "http://schemas.openxmlformats.org/drawingml/2006/chartDrawing";

    /// <summary>OPC content type for <c>ChartStylePart</c> (<c>charts/style*.xml</c>).</summary>
    public const string StyleContentType =
        "application/vnd.ms-office.chartstyle+xml";

    /// <summary>OPC content type for <c>ChartColorStylePart</c> (<c>charts/colors*.xml</c>).</summary>
    public const string ColorStyleContentType =
        "application/vnd.ms-office.chartcolorstyle+xml";

    /// <summary>OPC content type for <c>ChartDrawingPart</c> (<c>drawings/drawing*.xml</c>).</summary>
    public const string DrawingContentType =
        "application/vnd.openxmlformats-officedocument.drawingml.chartshapes+xml";

    /// <summary>OPC relationship type linking a <c>ChartPart</c> to a <c>ChartStylePart</c>.</summary>
    public const string StyleRelType =
        "http://schemas.microsoft.com/office/2011/relationships/chartStyle";

    /// <summary>OPC relationship type linking a <c>ChartPart</c> to a <c>ChartColorStylePart</c>.</summary>
    public const string ColorStyleRelType =
        "http://schemas.microsoft.com/office/2011/relationships/chartColorStyle";

    /// <summary>OPC relationship type linking a <c>ChartPart</c> to a <c>ChartDrawingPart</c>.</summary>
    public const string DrawingRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/chartUserShapes";

    private static readonly XNamespace Cs = ChartStyleNamespace;
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Cdr = ChartDrawingNamespace;
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string[] LineSeparators = ["\r\n", "\n", "\r"];

    /// <summary>
    /// Strict ECMA / MS-ODRAWXML sequence of all 29 required <c>CT_StyleEntry</c> elements inside <c>cs:chartStyle</c>.
    /// </summary>
    private static readonly string[] RequiredStyleEntryNames =
    [
        "axisTitle",
        "categoryAxis",
        "chartArea",
        "dataLabel",
        "dataPoint",
        "dataPoint3D",
        "dataPointLine",
        "dataPointMarker",
        "dataPointWireframe",
        "dataTable",
        "downBar",
        "dropLine",
        "errorBar",
        "floor",
        "gridlineMajor",
        "gridlineMinor",
        "hiLoLine",
        "leaderLine",
        "legend",
        "plotArea",
        "plotArea3D",
        "seriesAxis",
        "seriesLine",
        "title",
        "trendline",
        "trendlineLabel",
        "upBar",
        "valueAxis",
        "wall"
    ];

    /// <summary>
    /// Builds a schema-valid <c>cs:chartStyle</c> XML document for <c>ChartStylePart</c>.
    /// </summary>
    /// <param name="accentHex">
    /// Optional 6-digit RGB hex accent color (with or without leading <c>#</c>).
    /// When omitted, defaults to <see cref="ChartBuilder.DefaultPaletteColors"/> primary accent.
    /// </param>
    /// <returns>The serialized UTF-8 XML string for <c>ChartStylePart</c>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="accentHex"/> is non-empty and not a valid RGB hex string.</exception>
    public static string BuildDefaultChartStyleXml(string? accentHex = null)
    {
        string normalizedAccent = string.IsNullOrWhiteSpace(accentHex)
            ? ChartBuilder.DefaultPaletteColors[0]
            : DocumentColor.NormalizeHex(accentHex);

        var root = new XElement(Cs + "chartStyle",
            new XAttribute(XNamespace.Xmlns + "cs", Cs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute("id", "201"));

        for (int i = 0; i < RequiredStyleEntryNames.Length; i++)
        {
            string entryName = RequiredStyleEntryNames[i];
            bool isAccentSeriesEntry = entryName is
                "dataPoint" or "dataPoint3D" or "dataPointLine" or "dataPointMarker" or "dataPointWireframe" or "trendline";
            bool isTitleEntry = entryName is "title" or "axisTitle";

            XElement lnRef = new(Cs + "lnRef", new XAttribute("idx", isAccentSeriesEntry ? "1" : "0"));
            if (isAccentSeriesEntry)
            {
                lnRef.Add(new XElement(A + "srgbClr", new XAttribute("val", normalizedAccent)));
            }
            else if (entryName is "gridlineMajor" or "gridlineMinor" or "leaderLine" or "seriesLine" or "hiLoLine" or "dropLine" or "errorBar")
            {
                lnRef.Add(new XElement(A + "schemeClr", new XAttribute("val", "tx1")));
            }

            XElement fillRef = new(Cs + "fillRef", new XAttribute("idx", isAccentSeriesEntry ? "1" : "0"));
            if (isAccentSeriesEntry)
            {
                fillRef.Add(new XElement(A + "srgbClr", new XAttribute("val", normalizedAccent)));
            }
            else if (entryName is "chartArea" or "plotArea" or "plotArea3D")
            {
                fillRef.Add(new XElement(A + "schemeClr", new XAttribute("val", "bg1")));
            }

            XElement effectRef = new(Cs + "effectRef", new XAttribute("idx", "0"));
            XElement fontRef = new(Cs + "fontRef",
                new XAttribute("idx", isTitleEntry ? "major" : "minor"),
                new XElement(A + "schemeClr", new XAttribute("val", "tx1")));

            root.Add(new XElement(Cs + entryName, lnRef, fillRef, effectRef, fontRef));
        }

        return SerializeXmlDocument(new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root));
    }

    /// <summary>
    /// Builds a schema-valid <c>cs:colorStyle</c> XML document for <c>ChartColorStylePart</c>.
    /// </summary>
    /// <param name="paletteHex">
    /// Optional ordered list of RGB hex colors (with or without leading <c>#</c>).
    /// When <see langword="null"/> or empty, defaults to <see cref="ChartBuilder.DefaultPaletteColors"/>.
    /// </param>
    /// <returns>The serialized UTF-8 XML string for <c>ChartColorStylePart</c>.</returns>
    /// <exception cref="ArgumentException">Thrown when any entry in <paramref name="paletteHex"/> is not a valid RGB hex string.</exception>
    public static string BuildDefaultChartColorStyleXml(IReadOnlyList<string>? paletteHex = null)
    {
        IReadOnlyList<string> sourceColors = paletteHex is { Count: > 0 }
            ? paletteHex
            : ChartBuilder.DefaultPaletteColors;

        var root = new XElement(Cs + "colorStyle",
            new XAttribute(XNamespace.Xmlns + "cs", Cs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute("meth", "cycle"),
            new XAttribute("id", "10"));

        for (int i = 0; i < sourceColors.Count; i++)
        {
            string normalized = DocumentColor.NormalizeHex(sourceColors[i]);
            root.Add(new XElement(A + "srgbClr", new XAttribute("val", normalized)));
        }

        return SerializeXmlDocument(new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root));
    }

    /// <summary>
    /// Builds a schema-valid <c>c:userShapes</c> XML document for <c>ChartDrawingPart</c> containing
    /// <c>cdr:relSizeAnchor</c> / <c>cdr:sp</c> overlay shapes.
    /// </summary>
    /// <param name="shapes">The ordered collection of chart user shapes to serialize.</param>
    /// <returns>The serialized UTF-8 XML string for <c>ChartDrawingPart</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="shapes"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="shapes"/> contains a <see langword="null"/> entry or invalid hex color.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when any shape coordinate is non-finite.</exception>
    public static string BuildUserShapesXml(IReadOnlyList<ChartUserShapeModel> shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);

        var root = new XElement(C + "userShapes",
            new XAttribute(XNamespace.Xmlns + "c", C.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "cdr", Cdr.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName));

        for (int i = 0; i < shapes.Count; i++)
        {
            ChartUserShapeModel? shape = shapes[i];
            if (shape is null)
            {
                throw new ArgumentException("Chart user shapes cannot contain null entries.", nameof(shapes));
            }

            double fromX = ValidateAndClampUnitCoordinate(shape.FromX, nameof(shape.FromX));
            double fromY = ValidateAndClampUnitCoordinate(shape.FromY, nameof(shape.FromY));
            double toX = ValidateAndClampUnitCoordinate(shape.ToX, nameof(shape.ToX));
            double toY = ValidateAndClampUnitCoordinate(shape.ToY, nameof(shape.ToY));

            var spPr = new XElement(Cdr + "spPr",
                new XElement(A + "prstGeom",
                    new XAttribute("prst", "rect"),
                    new XElement(A + "avLst")));

            if (!string.IsNullOrWhiteSpace(shape.FillHex))
            {
                string fill = DocumentColor.NormalizeHex(shape.FillHex);
                spPr.Add(new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", fill))));
            }
            else
            {
                spPr.Add(new XElement(A + "noFill"));
            }

            if (!string.IsNullOrWhiteSpace(shape.StrokeHex))
            {
                string stroke = DocumentColor.NormalizeHex(shape.StrokeHex);
                spPr.Add(new XElement(A + "ln",
                    new XAttribute("w", "12700"),
                    new XElement(A + "solidFill",
                        new XElement(A + "srgbClr", new XAttribute("val", stroke)))));
            }
            else
            {
                spPr.Add(new XElement(A + "ln", new XElement(A + "noFill")));
            }

            XElement txBody = BuildUserShapeTextBody(shape.Text);

            root.Add(new XElement(Cdr + "relSizeAnchor",
                new XElement(Cdr + "from",
                    new XElement(Cdr + "x", fromX.ToString("G17", CultureInfo.InvariantCulture)),
                    new XElement(Cdr + "y", fromY.ToString("G17", CultureInfo.InvariantCulture))),
                new XElement(Cdr + "to",
                    new XElement(Cdr + "x", toX.ToString("G17", CultureInfo.InvariantCulture)),
                    new XElement(Cdr + "y", toY.ToString("G17", CultureInfo.InvariantCulture))),
                new XElement(Cdr + "sp",
                    new XElement(Cdr + "nvSpPr",
                        new XElement(Cdr + "cNvPr",
                            new XAttribute("id", (i + 2).ToString(CultureInfo.InvariantCulture)),
                            new XAttribute("name", string.Create(CultureInfo.InvariantCulture, $"ChartShape {i + 1}"))),
                        new XElement(Cdr + "cNvSpPr")),
                    spPr,
                    txBody)));
        }

        return SerializeXmlDocument(new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root));
    }

    private static double ValidateAndClampUnitCoordinate(double value, string paramName)
    {
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(paramName, value, "Chart user shape coordinates must be finite numbers.");
        }

        return Math.Clamp(value, 0.0, 1.0);
    }

    private static XElement BuildUserShapeTextBody(string? text)
    {
        var txBody = new XElement(Cdr + "txBody",
            new XElement(A + "bodyPr",
                new XAttribute("wrap", "square"),
                new XAttribute("anchor", "ctr")),
            new XElement(A + "lstStyle"));

        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text ?? string.Empty);
        if (clean.Length == 0)
        {
            txBody.Add(new XElement(A + "p",
                new XElement(A + "endParaRPr", new XAttribute("lang", "en-US"))));
            return txBody;
        }

        string[] lines = clean.Split(LineSeparators, StringSplitOptions.None);
        for (int i = 0; i < lines.Length; i++)
        {
            txBody.Add(new XElement(A + "p",
                new XElement(A + "pPr", new XAttribute("algn", "ctr")),
                new XElement(A + "r",
                    new XElement(A + "rPr",
                        new XAttribute("lang", "en-US"),
                        new XAttribute("sz", "1000")),
                    new XElement(A + "t", lines[i]))));
        }

        return txBody;
    }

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
