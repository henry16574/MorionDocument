using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace Morion.Document.Diagrams;

public static partial class SmartArtXmlCodec
{
    /// <summary>
    /// Reads a complete <see cref="SmartArtReadDiagram"/> from a SmartArt <c>dgm:dataModel</c> part
    /// and optional companion <c>dgm:layoutDef</c>, <c>dgm:colorsDef</c>, and <c>dsp:drawing</c> parts.
    /// </summary>
    /// <param name="dataDoc">The loaded <c>dgm:dataModel</c> XML document.</param>
    /// <param name="layoutDoc">Optional <c>dgm:layoutDef</c> XML document used to recover <see cref="SmartArtLayoutKind"/>.</param>
    /// <param name="colorsDoc">Optional <c>dgm:colorsDef</c> XML document used to recover the primary accent color hex.</param>
    /// <param name="drawingDoc">Optional <c>dsp:drawing</c> XML document used to count rendered fallback shapes.</param>
    /// <returns>A complete <see cref="SmartArtReadDiagram"/> snapshot.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dataDoc"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">Thrown when <paramref name="dataDoc"/> does not have a <c>dataModel</c> root.</exception>
    public static SmartArtReadDiagram ReadDiagram(
        XDocument dataDoc,
        XDocument? layoutDoc = null,
        XDocument? colorsDoc = null,
        XDocument? drawingDoc = null)
    {
        ArgumentNullException.ThrowIfNull(dataDoc);

        IReadOnlyList<SmartArtNode> nodes = ReadNodes(dataDoc);
        var plainTextLines = new List<string>();
        CollectPlainTextLines(nodes, plainTextLines);

        SmartArtLayoutKind layout = ResolveLayoutKind(dataDoc, layoutDoc);
        string? accentColorHex = ExtractAccentColorHex(colorsDoc);
        int fallbackShapeCount = CountFallbackShapes(drawingDoc);

        return new SmartArtReadDiagram(
            layout,
            accentColorHex,
            nodes,
            plainTextLines,
            fallbackShapeCount);
    }

    private static SmartArtLayoutKind ResolveLayoutKind(XDocument dataDoc, XDocument? layoutDoc)
    {
        if (layoutDoc?.Root is { } layoutRoot)
        {
            string? uniqueId = (string?)layoutRoot.Attribute("uniqueId");
            if (TryMatchLayoutToken(uniqueId, out SmartArtLayoutKind fromUniqueId))
            {
                return fromUniqueId;
            }

            XElement? catLst = Child(layoutRoot, "catLst");
            string? catType = (string?)Child(catLst, "cat")?.Attribute("type");
            if (TryMatchLayoutToken(catType, out SmartArtLayoutKind fromCat))
            {
                return fromCat;
            }

            XElement? layoutNode = Child(layoutRoot, "layoutNode");
            string? algType = (string?)Child(layoutNode, "alg")?.Attribute("type");
            if (TryMatchAlgorithmToken(algType, out SmartArtLayoutKind fromAlg))
            {
                return fromAlg;
            }
        }

        if (dataDoc.Root is { } dataRoot)
        {
            XElement? ptLst = Child(dataRoot, "ptLst");
            foreach (XElement pt in Children(ptLst, "pt"))
            {
                if (!string.Equals((string?)pt.Attribute("type"), "doc", StringComparison.Ordinal))
                {
                    continue;
                }

                XElement? prSet = Child(pt, "prSet");
                if (prSet is not null)
                {
                    if (TryMatchLayoutToken((string?)prSet.Attribute("loTypeId"), out SmartArtLayoutKind fromLoType))
                    {
                        return fromLoType;
                    }

                    if (TryMatchLayoutToken((string?)prSet.Attribute("loCatId"), out SmartArtLayoutKind fromLoCat))
                    {
                        return fromLoCat;
                    }
                }

                break;
            }
        }

        return SmartArtLayoutKind.BasicProcess;
    }

    private static bool TryMatchLayoutToken(string? token, out SmartArtLayoutKind layout)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            layout = default;
            return false;
        }

        if (token.Contains("cycle", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.BasicCycle;
            return true;
        }

        if (token.Contains("hierarchy", StringComparison.OrdinalIgnoreCase) ||
            token.Contains("orgChart", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.Hierarchy;
            return true;
        }

        if (token.Contains("blockList", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("list", StringComparison.OrdinalIgnoreCase) ||
            token.EndsWith("/list", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.BasicBlockList;
            return true;
        }

        if (token.Contains("relationship", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.BasicRelationship;
            return true;
        }

        if (token.Contains("process", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.BasicProcess;
            return true;
        }

        layout = default;
        return false;
    }

    private static bool TryMatchAlgorithmToken(string? algType, out SmartArtLayoutKind layout)
    {
        if (string.IsNullOrWhiteSpace(algType))
        {
            layout = default;
            return false;
        }

        if (string.Equals(algType, "cycle", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.BasicCycle;
            return true;
        }

        if (string.Equals(algType, "hierRoot", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(algType, "hierChild", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.Hierarchy;
            return true;
        }

        if (string.Equals(algType, "snake", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.BasicBlockList;
            return true;
        }

        if (string.Equals(algType, "lin", StringComparison.OrdinalIgnoreCase))
        {
            layout = SmartArtLayoutKind.BasicProcess;
            return true;
        }

        layout = default;
        return false;
    }

    private static string? ExtractAccentColorHex(XDocument? colorsDoc)
    {
        if (colorsDoc?.Root is null)
        {
            return null;
        }

        XElement? preferredLabel = null;
        foreach (XElement styleLbl in Children(colorsDoc.Root, "styleLbl"))
        {
            if (string.Equals((string?)styleLbl.Attribute("name"), "node0", StringComparison.Ordinal))
            {
                preferredLabel = styleLbl;
                break;
            }
        }

        if (preferredLabel is not null)
        {
            string? fromNode0 = ExtractFirstSrgbClr(Child(preferredLabel, "fillClrLst"));
            if (fromNode0 is not null)
            {
                return fromNode0;
            }
        }

        foreach (XElement el in colorsDoc.Root.Descendants())
        {
            if (string.Equals(el.Name.LocalName, "fillClrLst", StringComparison.Ordinal))
            {
                string? fromFill = ExtractFirstSrgbClr(el);
                if (fromFill is not null)
                {
                    return fromFill;
                }
            }
        }

        return ExtractFirstSrgbClr(colorsDoc.Root);
    }

    private static string? ExtractFirstSrgbClr(XElement? container)
    {
        if (container is null)
        {
            return null;
        }

        foreach (XElement el in container.Descendants())
        {
            if (!string.Equals(el.Name.LocalName, "srgbClr", StringComparison.Ordinal))
            {
                continue;
            }

            string? raw = (string?)el.Attribute("val");
            if (DocumentColor.TryNormalizeHex(raw, out string normalized))
            {
                return normalized;
            }
        }

        return null;
    }

    private static int CountFallbackShapes(XDocument? drawingDoc)
    {
        if (drawingDoc?.Root is null)
        {
            return 0;
        }

        int count = 0;
        foreach (XElement el in drawingDoc.Root.Descendants())
        {
            if (string.Equals(el.Name.LocalName, "sp", StringComparison.Ordinal))
            {
                count++;
            }
        }

        return count;
    }
}
