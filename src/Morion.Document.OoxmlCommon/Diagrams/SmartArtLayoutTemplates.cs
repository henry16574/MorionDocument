using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Diagrams;

internal readonly record struct SmartArtLayoutDescriptor(
    string UniqueId,
    string CategoryId,
    string Title,
    string Description,
    string ShapePreset);

internal readonly record struct SmartArtPalette(
    string FillHex,
    string BorderHex,
    string SecondaryFillHex,
    string TextHex);

internal readonly record struct FlattenedSmartArtNode(
    string ModelId,
    string LogicalId,
    string Text,
    string ParentModelId,
    int Depth,
    int ChildOrdinal,
    int GlobalIndex);

internal static class SmartArtLayoutTemplates
{
    internal static readonly XNamespace Dgm = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
    internal static readonly XNamespace Dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";
    internal static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    internal const string ColorsUniqueId = "urn:morion.document/smartart/colors/accent";
    internal const string ColorsCategoryId = "accent1";
    internal const string QuickStyleUniqueId = "urn:morion.document/smartart/quickstyle/simple";
    internal const string QuickStyleCategoryId = "simple";

    private const string DefaultAccentHex = "0F6CBD";
    private const long CanvasWidthEmu = 7_315_200L;
    private const long CanvasHeightEmu = 4_114_800L;
    private const long CanvasMarginEmu = 182_880L;

    internal static SmartArtLayoutDescriptor GetDescriptor(SmartArtLayoutKind layout) => layout switch
    {
        SmartArtLayoutKind.BasicProcess => new SmartArtLayoutDescriptor(
            "urn:morion.document/smartart/layout/basicProcess",
            "process",
            "Basic Process",
            "Sequential left-to-right process steps.",
            "roundRect"),
        SmartArtLayoutKind.BasicCycle => new SmartArtLayoutDescriptor(
            "urn:morion.document/smartart/layout/basicCycle",
            "cycle",
            "Basic Cycle",
            "Circular sequence of repeating stages.",
            "ellipse"),
        SmartArtLayoutKind.Hierarchy => new SmartArtLayoutDescriptor(
            "urn:morion.document/smartart/layout/hierarchy",
            "hierarchy",
            "Hierarchy",
            "Top-down multi-level organizational hierarchy.",
            "roundRect"),
        SmartArtLayoutKind.BasicBlockList => new SmartArtLayoutDescriptor(
            "urn:morion.document/smartart/layout/basicBlockList",
            "list",
            "Basic Block List",
            "Balanced grid of block items.",
            "roundRect"),
        SmartArtLayoutKind.BasicRelationship => new SmartArtLayoutDescriptor(
            "urn:morion.document/smartart/layout/basicRelationship",
            "relationship",
            "Basic Relationship",
            "Interconnected concept blocks.",
            "roundRect"),
        _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unsupported SmartArt layout kind.")
    };

    internal static SmartArtPalette BuildPalette(string? accentColorHex)
    {
        string fillHex = NormalizeAccentHex(accentColorHex);
        int r = int.Parse(fillHex.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        int g = int.Parse(fillHex.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        int b = int.Parse(fillHex.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        string borderHex = FormatHex(
            (int)Math.Round(r * 0.72),
            (int)Math.Round(g * 0.72),
            (int)Math.Round(b * 0.72));

        string secondaryFillHex = FormatHex(
            Math.Min(255, r + (int)Math.Round((255 - r) * 0.22)),
            Math.Min(255, g + (int)Math.Round((255 - g) * 0.22)),
            Math.Min(255, b + (int)Math.Round((255 - b) * 0.22)));

        double luminance = (0.299 * r) + (0.587 * g) + (0.114 * b);
        string textHex = luminance >= 175.0 ? "1F1F1F" : "FFFFFF";

        return new SmartArtPalette(fillHex, borderHex, secondaryFillHex, textHex);
    }

    internal static XDocument BuildLayoutDocument(SmartArtLayoutKind layout)
    {
        SmartArtLayoutDescriptor desc = GetDescriptor(layout);

        XElement rootAlg = layout switch
        {
            SmartArtLayoutKind.BasicProcess => new XElement(Dgm + "alg",
                new XAttribute("type", "lin"),
                new XElement(Dgm + "param", new XAttribute("type", "linDir"), new XAttribute("val", "fromL"))),
            SmartArtLayoutKind.BasicCycle => new XElement(Dgm + "alg",
                new XAttribute("type", "cycle"),
                new XElement(Dgm + "param", new XAttribute("type", "stAng"), new XAttribute("val", "0")),
                new XElement(Dgm + "param", new XAttribute("type", "spanAng"), new XAttribute("val", "360"))),
            SmartArtLayoutKind.Hierarchy => new XElement(Dgm + "alg",
                new XAttribute("type", "hierRoot")),
            SmartArtLayoutKind.BasicBlockList => new XElement(Dgm + "alg",
                new XAttribute("type", "snake"),
                new XElement(Dgm + "param", new XAttribute("type", "grDir"), new XAttribute("val", "tL")),
                new XElement(Dgm + "param", new XAttribute("type", "flowDir"), new XAttribute("val", "row"))),
            SmartArtLayoutKind.BasicRelationship => new XElement(Dgm + "alg",
                new XAttribute("type", "lin"),
                new XElement(Dgm + "param", new XAttribute("type", "linDir"), new XAttribute("val", "fromL"))),
            _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unsupported SmartArt layout kind.")
        };

        string forEachAxis = layout == SmartArtLayoutKind.Hierarchy ? "des" : "ch";

        var root = new XElement(Dgm + "layoutDef",
            new XAttribute(XNamespace.Xmlns + "dgm", Dgm.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute("uniqueId", desc.UniqueId),
            new XAttribute("minVer", Dgm.NamespaceName),
            new XElement(Dgm + "title", new XAttribute("val", desc.Title)),
            new XElement(Dgm + "desc", new XAttribute("val", desc.Description)),
            new XElement(Dgm + "catLst",
                new XElement(Dgm + "cat",
                    new XAttribute("type", desc.CategoryId),
                    new XAttribute("pri", "1000"))),
            new XElement(Dgm + "layoutNode",
                new XAttribute("name", "diagram"),
                rootAlg,
                new XElement(Dgm + "shape"),
                new XElement(Dgm + "forEach",
                    new XAttribute("name", "nodes"),
                    new XAttribute("axis", forEachAxis),
                    new XAttribute("ptType", "node"),
                    new XElement(Dgm + "layoutNode",
                        new XAttribute("name", "node"),
                        new XAttribute("styleLbl", "node0"),
                        new XElement(Dgm + "alg", new XAttribute("type", "tx")),
                        new XElement(Dgm + "shape", new XAttribute("type", desc.ShapePreset)),
                        new XElement(Dgm + "presOf",
                            new XAttribute("axis", "self"),
                            new XAttribute("ptType", "node"))))));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildColorsDocument(SmartArtPalette palette)
    {
        var root = new XElement(Dgm + "colorsDef",
            new XAttribute(XNamespace.Xmlns + "dgm", Dgm.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute("uniqueId", ColorsUniqueId),
            new XElement(Dgm + "title", new XAttribute("val", "Morion Accent")),
            new XElement(Dgm + "desc", new XAttribute("val", "Theme-aligned accent palette for SmartArt diagrams.")),
            new XElement(Dgm + "catLst",
                new XElement(Dgm + "cat",
                    new XAttribute("type", ColorsCategoryId),
                    new XAttribute("pri", "1000"))),
            BuildColorStyleLabel("node0", palette.FillHex, palette.BorderHex, palette.TextHex),
            BuildColorStyleLabel("node1", palette.SecondaryFillHex, palette.BorderHex, palette.TextHex),
            BuildColorStyleLabel("sibTrans0", palette.BorderHex, palette.BorderHex, palette.TextHex),
            BuildColorStyleLabel("parTrans0", palette.BorderHex, palette.BorderHex, palette.TextHex));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildQuickStyleDocument()
    {
        var root = new XElement(Dgm + "styleDef",
            new XAttribute(XNamespace.Xmlns + "dgm", Dgm.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            new XAttribute("uniqueId", QuickStyleUniqueId),
            new XAttribute("minVer", Dgm.NamespaceName),
            new XElement(Dgm + "title", new XAttribute("val", "Simple Fill")),
            new XElement(Dgm + "desc", new XAttribute("val", "Clean flat SmartArt quick style.")),
            new XElement(Dgm + "catLst",
                new XElement(Dgm + "cat",
                    new XAttribute("type", QuickStyleCategoryId),
                    new XAttribute("pri", "1000"))),
            BuildQuickStyleLabel("node0"),
            BuildQuickStyleLabel("node1"),
            BuildQuickStyleLabel("sibTrans0"),
            BuildQuickStyleLabel("parTrans0"));

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    internal static XDocument BuildDrawingDocument(
        SmartArtLayoutKind layout,
        List<FlattenedSmartArtNode> nodes,
        SmartArtPalette palette)
    {
        var spTree = new XElement(Dsp + "spTree",
            new XElement(Dsp + "nvGrpSpPr",
                new XElement(Dsp + "cNvPr",
                    new XAttribute("id", "0"),
                    new XAttribute("name", string.Empty)),
                new XElement(Dsp + "cNvGrpSpPr")),
            new XElement(Dsp + "grpSpPr"));

        if (nodes.Count > 0)
        {
            switch (layout)
            {
                case SmartArtLayoutKind.BasicProcess:
                    PopulateLinearFlowShapes(spTree, nodes, palette, connectorPreset: "rightArrow", nodePreset: "roundRect");
                    break;
                case SmartArtLayoutKind.BasicCycle:
                    PopulateCycleShapes(spTree, nodes, palette);
                    break;
                case SmartArtLayoutKind.Hierarchy:
                    PopulateHierarchyShapes(spTree, nodes, palette);
                    break;
                case SmartArtLayoutKind.BasicBlockList:
                    PopulateBlockListShapes(spTree, nodes, palette);
                    break;
                case SmartArtLayoutKind.BasicRelationship:
                    PopulateLinearFlowShapes(spTree, nodes, palette, connectorPreset: "leftRightArrow", nodePreset: "roundRect");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(layout), layout, "Unsupported SmartArt layout kind.");
            }
        }

        var root = new XElement(Dsp + "drawing",
            new XAttribute(XNamespace.Xmlns + "dsp", Dsp.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            spTree);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static void PopulateLinearFlowShapes(
        XElement spTree,
        List<FlattenedSmartArtNode> nodes,
        SmartArtPalette palette,
        string connectorPreset,
        string nodePreset)
    {
        int count = nodes.Count;
        long usableWidth = CanvasWidthEmu - (2L * CanvasMarginEmu);
        long arrowGap = count > 1 ? Math.Min(360_000L, usableWidth / Math.Max(4, count * 3)) : 0L;
        long totalArrowSpace = arrowGap * (count - 1);
        long nodeWidth = Math.Max(450_000L, (usableWidth - totalArrowSpace) / count);
        long nodeHeight = Math.Min(1_500_000L, CanvasHeightEmu - (2L * CanvasMarginEmu));
        long y = (CanvasHeightEmu - nodeHeight) / 2L;

        int shapeId = 1;
        int connectorOrdinal = 1;

        for (int i = 0; i < count; i++)
        {
            long x = CanvasMarginEmu + (i * (nodeWidth + arrowGap));
            string fill = (i % 2 == 0) ? palette.FillHex : palette.SecondaryFillHex;
            spTree.Add(CreateNodeShape(
                shapeId++,
                nodes[i],
                x,
                y,
                nodeWidth,
                nodeHeight,
                nodePreset,
                fill,
                palette.BorderHex,
                palette.TextHex));

            if (i + 1 < count && arrowGap > 0)
            {
                long arrowW = Math.Max(120_000L, (arrowGap * 7L) / 10L);
                long arrowH = Math.Min(360_000L, nodeHeight / 3L);
                long arrowX = x + nodeWidth + ((arrowGap - arrowW) / 2L);
                long arrowY = y + ((nodeHeight - arrowH) / 2L);
                spTree.Add(CreateDecorativeShape(
                    shapeId++,
                    FormatConnectorModelId(connectorOrdinal++),
                    string.Create(CultureInfo.InvariantCulture, $"Connector {i + 1}"),
                    arrowX,
                    arrowY,
                    arrowW,
                    arrowH,
                    connectorPreset,
                    palette.BorderHex));
            }
        }
    }

    private static void PopulateCycleShapes(
        XElement spTree,
        List<FlattenedSmartArtNode> nodes,
        SmartArtPalette palette)
    {
        int count = nodes.Count;
        double centerX = CanvasWidthEmu / 2.0;
        double centerY = CanvasHeightEmu / 2.0;

        long nodeWidth = count <= 4 ? 1_450_000L : Math.Max(850_000L, 4_800_000L / count);
        long nodeHeight = count <= 4 ? 1_050_000L : Math.Max(680_000L, 3_600_000L / count);

        double radiusX = count == 1
            ? 0.0
            : Math.Max(0.0, ((CanvasWidthEmu - (2L * CanvasMarginEmu) - nodeWidth) / 2.0) * 0.85);
        double radiusY = count == 1
            ? 0.0
            : Math.Max(0.0, ((CanvasHeightEmu - (2L * CanvasMarginEmu) - nodeHeight) / 2.0) * 0.85);

        int shapeId = 1;
        for (int i = 0; i < count; i++)
        {
            double angle = (-Math.PI / 2.0) + ((2.0 * Math.PI * i) / count);
            long x = Math.Max(0L, (long)Math.Round(centerX + (radiusX * Math.Cos(angle)) - (nodeWidth / 2.0)));
            long y = Math.Max(0L, (long)Math.Round(centerY + (radiusY * Math.Sin(angle)) - (nodeHeight / 2.0)));
            string fill = (i % 2 == 0) ? palette.FillHex : palette.SecondaryFillHex;

            spTree.Add(CreateNodeShape(
                shapeId++,
                nodes[i],
                x,
                y,
                nodeWidth,
                nodeHeight,
                "ellipse",
                fill,
                palette.BorderHex,
                palette.TextHex));
        }
    }

    private static void PopulateHierarchyShapes(
        XElement spTree,
        List<FlattenedSmartArtNode> nodes,
        SmartArtPalette palette)
    {
        int maxDepth = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Depth > maxDepth)
            {
                maxDepth = nodes[i].Depth;
            }
        }

        int levels = maxDepth + 1;
        var byDepth = new List<FlattenedSmartArtNode>[levels];
        for (int d = 0; d < levels; d++)
        {
            byDepth[d] = [];
        }

        for (int i = 0; i < nodes.Count; i++)
        {
            byDepth[nodes[i].Depth].Add(nodes[i]);
        }

        long usableWidth = CanvasWidthEmu - (2L * CanvasMarginEmu);
        long usableHeight = CanvasHeightEmu - (2L * CanvasMarginEmu);
        long verticalGap = levels > 1 ? Math.Min(360_000L, usableHeight / (levels * 3L)) : 0L;
        long rowHeight = Math.Max(450_000L, (usableHeight - (verticalGap * (levels - 1))) / levels);

        var rects = new Dictionary<string, (long X, long Y, long Cx, long Cy)>(StringComparer.OrdinalIgnoreCase);
        int shapeId = 1;
        int connectorOrdinal = 1;

        for (int d = 0; d < levels; d++)
        {
            List<FlattenedSmartArtNode> row = byDepth[d];
            if (row.Count == 0)
            {
                continue;
            }

            long hGap = row.Count > 1 ? Math.Min(260_000L, usableWidth / Math.Max(4, row.Count * 4)) : 0L;
            long maxBoxWidth = Math.Min(2_200_000L, (usableWidth - (hGap * (row.Count - 1))) / row.Count);
            long boxWidth = Math.Max(450_000L, maxBoxWidth);
            long totalRowWidth = (boxWidth * row.Count) + (hGap * (row.Count - 1));
            long startX = Math.Max(CanvasMarginEmu, (CanvasWidthEmu - totalRowWidth) / 2L);
            long y = CanvasMarginEmu + (d * (rowHeight + verticalGap));
            string fill = d == 0 ? palette.FillHex : palette.SecondaryFillHex;

            for (int c = 0; c < row.Count; c++)
            {
                FlattenedSmartArtNode item = row[c];
                long x = startX + (c * (boxWidth + hGap));
                rects[item.ModelId] = (x, y, boxWidth, rowHeight);

                spTree.Add(CreateNodeShape(
                    shapeId++,
                    item,
                    x,
                    y,
                    boxWidth,
                    rowHeight,
                    "roundRect",
                    fill,
                    palette.BorderHex,
                    palette.TextHex));

                if (d > 0 && rects.TryGetValue(item.ParentModelId, out (long X, long Y, long Cx, long Cy) parentRect))
                {
                    long lineX = x + (boxWidth / 2L);
                    long lineY = parentRect.Y + parentRect.Cy;
                    long lineH = Math.Max(40_000L, y - lineY);
                    int linkOrdinal = connectorOrdinal++;
                    spTree.Add(CreateDecorativeShape(
                        shapeId++,
                        FormatConnectorModelId(linkOrdinal),
                        string.Create(CultureInfo.InvariantCulture, $"Hierarchy Link {linkOrdinal}"),
                        Math.Max(0L, lineX - 18_000L),
                        Math.Max(0L, lineY),
                        36_000L,
                        lineH,
                        "rect",
                        palette.BorderHex));
                }
            }
        }
    }

    private static void PopulateBlockListShapes(
        XElement spTree,
        List<FlattenedSmartArtNode> nodes,
        SmartArtPalette palette)
    {
        int count = nodes.Count;
        int cols = count <= 2 ? count : (int)Math.Ceiling(Math.Sqrt(count));
        int rows = (count + cols - 1) / cols;

        long usableWidth = CanvasWidthEmu - (2L * CanvasMarginEmu);
        long usableHeight = CanvasHeightEmu - (2L * CanvasMarginEmu);
        long gapX = cols > 1 ? 220_000L : 0L;
        long gapY = rows > 1 ? 220_000L : 0L;
        long boxWidth = Math.Max(450_000L, (usableWidth - (gapX * (cols - 1))) / cols);
        long boxHeight = Math.Max(450_000L, (usableHeight - (gapY * (rows - 1))) / rows);

        int shapeId = 1;
        for (int i = 0; i < count; i++)
        {
            int r = i / cols;
            int c = i % cols;
            long x = CanvasMarginEmu + (c * (boxWidth + gapX));
            long y = CanvasMarginEmu + (r * (boxHeight + gapY));
            string fill = ((r + c) % 2 == 0) ? palette.FillHex : palette.SecondaryFillHex;

            spTree.Add(CreateNodeShape(
                shapeId++,
                nodes[i],
                x,
                y,
                boxWidth,
                boxHeight,
                "roundRect",
                fill,
                palette.BorderHex,
                palette.TextHex));
        }
    }

    private static XElement CreateNodeShape(
        int shapeId,
        FlattenedSmartArtNode node,
        long x,
        long y,
        long cx,
        long cy,
        string presetGeom,
        string fillHex,
        string borderHex,
        string textHex)
    {
        var txBody = new XElement(Dsp + "txBody",
            new XElement(A + "bodyPr",
                new XAttribute("wrap", "square"),
                new XAttribute("anchor", "ctr")),
            new XElement(A + "lstStyle"));

        foreach (XElement p in SmartArtXmlCodec.BuildDrawingParagraphs(node.Text, textHex))
        {
            txBody.Add(p);
        }

        return new XElement(Dsp + "sp",
            new XAttribute("modelId", node.ModelId),
            new XElement(Dsp + "nvSpPr",
                new XElement(Dsp + "cNvPr",
                    new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", string.Create(CultureInfo.InvariantCulture, $"SmartArt Node {node.GlobalIndex + 1}"))),
                new XElement(Dsp + "cNvSpPr")),
            new XElement(Dsp + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off",
                        new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                    new XElement(A + "ext",
                        new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
                new XElement(A + "prstGeom",
                    new XAttribute("prst", presetGeom),
                    new XElement(A + "avLst")),
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", fillHex))),
                new XElement(A + "ln",
                    new XAttribute("w", "12700"),
                    new XElement(A + "solidFill",
                        new XElement(A + "srgbClr", new XAttribute("val", borderHex))))),
            txBody);
    }

    private static XElement CreateDecorativeShape(
        int shapeId,
        string modelId,
        string name,
        long x,
        long y,
        long cx,
        long cy,
        string presetGeom,
        string fillHex)
    {
        return new XElement(Dsp + "sp",
            new XAttribute("modelId", modelId),
            new XElement(Dsp + "nvSpPr",
                new XElement(Dsp + "cNvPr",
                    new XAttribute("id", shapeId.ToString(CultureInfo.InvariantCulture)),
                    new XAttribute("name", name)),
                new XElement(Dsp + "cNvSpPr")),
            new XElement(Dsp + "spPr",
                new XElement(A + "xfrm",
                    new XElement(A + "off",
                        new XAttribute("x", x.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("y", y.ToString(CultureInfo.InvariantCulture))),
                    new XElement(A + "ext",
                        new XAttribute("cx", cx.ToString(CultureInfo.InvariantCulture)),
                        new XAttribute("cy", cy.ToString(CultureInfo.InvariantCulture)))),
                new XElement(A + "prstGeom",
                    new XAttribute("prst", presetGeom),
                    new XElement(A + "avLst")),
                new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", fillHex))),
                new XElement(A + "ln", new XElement(A + "noFill"))));
    }

    private static XElement BuildColorStyleLabel(string name, string fillHex, string lineHex, string textHex)
    {
        return new XElement(Dgm + "styleLbl",
            new XAttribute("name", name),
            new XElement(Dgm + "fillClrLst",
                new XAttribute("meth", "repeat"),
                new XAttribute("hueDir", "cw"),
                new XElement(A + "srgbClr", new XAttribute("val", fillHex))),
            new XElement(Dgm + "linClrLst",
                new XAttribute("meth", "repeat"),
                new XAttribute("hueDir", "cw"),
                new XElement(A + "srgbClr", new XAttribute("val", lineHex))),
            new XElement(Dgm + "txFillClrLst",
                new XAttribute("meth", "repeat"),
                new XAttribute("hueDir", "cw"),
                new XElement(A + "srgbClr", new XAttribute("val", textHex))));
    }

    private static XElement BuildQuickStyleLabel(string name)
    {
        return new XElement(Dgm + "styleLbl",
            new XAttribute("name", name),
            new XElement(Dgm + "style",
                new XElement(A + "lnRef",
                    new XAttribute("idx", "1"),
                    new XElement(A + "schemeClr", new XAttribute("val", "accent1"))),
                new XElement(A + "fillRef",
                    new XAttribute("idx", "1"),
                    new XElement(A + "schemeClr", new XAttribute("val", "accent1"))),
                new XElement(A + "effectRef",
                    new XAttribute("idx", "0"),
                    new XElement(A + "schemeClr", new XAttribute("val", "accent1"))),
                new XElement(A + "fontRef",
                    new XAttribute("idx", "minor"),
                    new XElement(A + "schemeClr", new XAttribute("val", "lt1")))));
    }

    private static string NormalizeAccentHex(string? accentColorHex)
    {
        if (string.IsNullOrWhiteSpace(accentColorHex))
        {
            return DefaultAccentHex;
        }

        ReadOnlySpan<char> trimmed = accentColorHex.AsSpan().Trim();
        if (trimmed.Length > 0 && trimmed[0] == '#')
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.Length != 6)
        {
            throw new ArgumentException(
                $"SmartArt accent color '{accentColorHex}' must be a 6-digit hexadecimal RGB value.",
                nameof(accentColorHex));
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            if (!char.IsAsciiHexDigit(trimmed[i]))
            {
                throw new ArgumentException(
                    $"SmartArt accent color '{accentColorHex}' contains non-hexadecimal character '{trimmed[i]}'.",
                    nameof(accentColorHex));
            }
        }

        return trimmed.ToString().ToUpperInvariant();
    }

    private static string FormatHex(int r, int g, int b) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{Math.Clamp(r, 0, 255):X2}{Math.Clamp(g, 0, 255):X2}{Math.Clamp(b, 0, 255):X2}");

    private static string FormatConnectorModelId(int ordinal) =>
        string.Create(CultureInfo.InvariantCulture, $"{{20000001-0000-4000-8000-{ordinal:X12}}}");
}
