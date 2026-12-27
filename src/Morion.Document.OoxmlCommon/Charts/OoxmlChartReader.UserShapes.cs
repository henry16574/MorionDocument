using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Charts;

public static partial class OoxmlChartReader
{
    /// <summary>
    /// Reads chart user shapes (<c>cdr:relSizeAnchor</c>/<c>cdr:sp</c>) from a <c>ChartDrawingPart</c>
    /// (<c>c:userShapes</c>) UTF-8 XML payload.
    /// </summary>
    /// <param name="utf8Xml">The UTF-8 XML bytes of the <c>c:userShapes</c> part.</param>
    /// <returns>An ordered list of parsed <see cref="ChartUserShapeModel"/> items.</returns>
    /// <exception cref="InvalidDataException">Thrown when <paramref name="utf8Xml"/> is empty or malformed.</exception>
    public static IReadOnlyList<ChartUserShapeModel> ReadUserShapes(ReadOnlySpan<byte> utf8Xml)
    {
        if (utf8Xml.IsEmpty)
        {
            throw new InvalidDataException("Chart user shapes XML payload cannot be empty.");
        }

        using var ms = new MemoryStream(utf8Xml.ToArray(), writable: false);
        return ReadUserShapes(OoxmlXmlSecurity.LoadSecureXDocument(ms));
    }

    /// <summary>
    /// Reads chart user shapes (<c>cdr:relSizeAnchor</c>/<c>cdr:sp</c>) from a <c>ChartDrawingPart</c>
    /// (<c>c:userShapes</c>) <see cref="XDocument"/>.
    /// </summary>
    /// <param name="userShapesDoc">The loaded <c>c:userShapes</c> XML document.</param>
    /// <returns>An ordered list of parsed <see cref="ChartUserShapeModel"/> items.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="userShapesDoc"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">Thrown when the document root is missing or is not <c>userShapes</c>.</exception>
    public static IReadOnlyList<ChartUserShapeModel> ReadUserShapes(XDocument userShapesDoc)
    {
        ArgumentNullException.ThrowIfNull(userShapesDoc);
        XElement root = userShapesDoc.Root
            ?? throw new InvalidDataException("Chart user shapes XML document is missing a root element.");

        if (!string.Equals(root.Name.LocalName, "userShapes", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Expected <userShapes> root element, but found <{root.Name.LocalName}>.");
        }

        var shapes = new List<ChartUserShapeModel>();
        foreach (XElement anchor in Children(root, "relSizeAnchor"))
        {
            XElement? fromEl = Child(anchor, "from");
            XElement? toEl = Child(anchor, "to");
            XElement? sp = Child(anchor, "sp");
            if (sp is null)
            {
                continue;
            }

            XElement? spPr = Child(sp, "spPr");
            string? fillHex = ExtractDirectSolidFillHex(spPr);
            string? strokeHex = ExtractLineStrokeHex(spPr);
            string text = ExtractDrawingTextBody(Child(sp, "txBody"));

            shapes.Add(new ChartUserShapeModel
            {
                FromX = ParseElementDouble(Child(fromEl, "x")),
                FromY = ParseElementDouble(Child(fromEl, "y")),
                ToX = ParseElementDouble(Child(toEl, "x")),
                ToY = ParseElementDouble(Child(toEl, "y")),
                Text = text,
                FillHex = fillHex,
                StrokeHex = strokeHex
            });
        }

        return shapes;
    }

    private static string? ExtractLineStrokeHex(XElement? spPr)
    {
        XElement? ln = Child(spPr, "ln");
        XElement? solidFill = Child(ln, "solidFill");
        string? raw = (string?)Child(solidFill, "srgbClr")?.Attribute("val");
        return DocumentColor.TryNormalizeHex(raw, out string norm) ? norm : null;
    }

    private static string ExtractDrawingTextBody(XElement? txBody)
    {
        if (txBody is null)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        bool firstParagraph = true;
        foreach (XElement p in Children(txBody, "p"))
        {
            if (!firstParagraph)
            {
                sb.Append('\n');
            }

            firstParagraph = false;
            foreach (XElement child in p.Elements())
            {
                if (child.Name.LocalName is "r" or "fld")
                {
                    XElement? t = Child(child, "t");
                    if (t is not null)
                    {
                        sb.Append(t.Value);
                    }
                }
                else if (child.Name.LocalName == "br")
                {
                    sb.Append('\n');
                }
            }
        }

        return sb.ToString();
    }

    private static double ParseElementDouble(XElement? el) =>
        double.TryParse(el?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && double.IsFinite(d)
            ? d
            : 0.0;
}
