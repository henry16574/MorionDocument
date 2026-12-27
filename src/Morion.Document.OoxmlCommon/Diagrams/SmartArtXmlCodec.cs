using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Morion.Document.Diagrams;

/// <summary>
/// Pure-BCL codec for cross-format OOXML SmartArt diagrams (<c>dgm:*</c> and <c>dsp:drawing</c>),
/// supporting 5-part package generation, hierarchical node reading, dual data/drawing text updates,
/// and plain-text extraction.
/// </summary>
public static partial class SmartArtXmlCodec
{
    /// <summary>OPC content type for SmartArt diagram data (<c>diagrams/data*.xml</c>).</summary>
    public const string DataContentType =
        "application/vnd.openxmlformats-officedocument.drawingml.diagramData+xml";

    /// <summary>OPC content type for SmartArt layout definitions (<c>diagrams/layout*.xml</c>).</summary>
    public const string LayoutContentType =
        "application/vnd.openxmlformats-officedocument.drawingml.diagramLayout+xml";

    /// <summary>OPC content type for SmartArt color transforms (<c>diagrams/colors*.xml</c>).</summary>
    public const string ColorsContentType =
        "application/vnd.openxmlformats-officedocument.drawingml.diagramColors+xml";

    /// <summary>OPC content type for SmartArt quick styles (<c>diagrams/quickStyle*.xml</c>).</summary>
    public const string QuickStyleContentType =
        "application/vnd.openxmlformats-officedocument.drawingml.diagramStyle+xml";

    /// <summary>OPC content type for SmartArt fallback drawing layouts (<c>diagrams/drawing*.xml</c>).</summary>
    public const string DrawingContentType =
        "application/vnd.ms-office.drawingml.diagramDrawing+xml";

    /// <summary>OPC relationship type for SmartArt diagram data parts.</summary>
    public const string DataRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramData";

    /// <summary>OPC relationship type for SmartArt layout definition parts.</summary>
    public const string LayoutRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramLayout";

    /// <summary>OPC relationship type for SmartArt color transform parts.</summary>
    public const string ColorsRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramColors";

    /// <summary>OPC relationship type for SmartArt quick style parts.</summary>
    public const string QuickStyleRelType =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramQuickStyle";

    /// <summary>OPC relationship type for SmartArt fallback drawing parts.</summary>
    public const string DrawingRelType =
        "http://schemas.microsoft.com/office/2007/relationships/diagramDrawing";

    private static readonly XNamespace Dgm = SmartArtLayoutTemplates.Dgm;
    private static readonly XNamespace A = SmartArtLayoutTemplates.A;
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string[] LineSeparators = ["\r\n", "\n", "\r"];

    private const string DocumentRootModelId = "{00000000-0000-0000-0000-000000000000}";

    /// <summary>
    /// Builds all five OOXML SmartArt parts (<c>data</c>, <c>layout</c>, <c>colors</c>, <c>quickStyle</c>,
    /// and <c>drawing</c>) for the given <see cref="SmartArtDiagramModel"/>.
    /// </summary>
    /// <param name="model">The SmartArt authoring model.</param>
    /// <returns>A <see cref="SmartArtPackageParts"/> record containing all five UTF-8 XML strings.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="model"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <see cref="SmartArtDiagramModel.Layout"/> is undefined.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <see cref="SmartArtDiagramModel.AccentColorHex"/> is invalid or any node entry is <see langword="null"/>.
    /// </exception>
    public static SmartArtPackageParts BuildParts(SmartArtDiagramModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!Enum.IsDefined(model.Layout))
        {
            throw new ArgumentOutOfRangeException(nameof(model), model.Layout, "Unsupported SmartArt layout kind.");
        }

        SmartArtPalette palette = SmartArtLayoutTemplates.BuildPalette(model.AccentColorHex);
        SmartArtLayoutDescriptor descriptor = SmartArtLayoutTemplates.GetDescriptor(model.Layout);

        var flattened = new List<FlattenedSmartArtNode>(model.Nodes.Count);
        var usedModelIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DocumentRootModelId };
        int nodeCounter = 0;

        FlattenNodes(model.Nodes, DocumentRootModelId, depth: 0, flattened, usedModelIds, ref nodeCounter);

        XDocument dataDoc = BuildDataDocument(descriptor, flattened);
        XDocument layoutDoc = SmartArtLayoutTemplates.BuildLayoutDocument(model.Layout);
        XDocument colorsDoc = SmartArtLayoutTemplates.BuildColorsDocument(palette);
        XDocument quickStyleDoc = SmartArtLayoutTemplates.BuildQuickStyleDocument();
        XDocument drawingDoc = SmartArtLayoutTemplates.BuildDrawingDocument(model.Layout, flattened, palette);

        return new SmartArtPackageParts(
            SerializeXmlDocument(dataDoc),
            SerializeXmlDocument(layoutDoc),
            SerializeXmlDocument(colorsDoc),
            SerializeXmlDocument(quickStyleDoc),
            SerializeXmlDocument(drawingDoc));
    }

    /// <summary>
    /// Reads the logical node hierarchy from a SmartArt <c>dgm:dataModel</c> XML document.
    /// </summary>
    /// <param name="dataDoc">The loaded <c>dgm:dataModel</c> XML document.</param>
    /// <returns>The ordered list of top-level <see cref="SmartArtNode"/> entries with nested children populated.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="dataDoc"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidDataException">Thrown when the document root is missing or is not <c>dataModel</c>.</exception>
    public static IReadOnlyList<SmartArtNode> ReadNodes(XDocument dataDoc)
    {
        ArgumentNullException.ThrowIfNull(dataDoc);
        XElement root = ValidateDataModelRoot(dataDoc);

        XElement? ptLst = Child(root, "ptLst");
        if (ptLst is null)
        {
            return [];
        }

        string? docModelId = null;
        var pointInfos = new Dictionary<string, ParsedPointInfo>(StringComparer.OrdinalIgnoreCase);
        var orderedContentIds = new List<string>();

        foreach (XElement pt in Children(ptLst, "pt"))
        {
            string? modelId = (string?)pt.Attribute("modelId");
            if (string.IsNullOrEmpty(modelId))
            {
                continue;
            }

            string? ptType = (string?)pt.Attribute("type");
            if (string.Equals(ptType, "doc", StringComparison.Ordinal))
            {
                docModelId ??= modelId;
                continue;
            }

            if (!IsContentPointType(ptType))
            {
                continue;
            }

            string logicalId = ResolveLogicalId(pt, modelId);
            string text = ExtractTextBody(Child(pt, "t"));
            if (pointInfos.TryAdd(modelId, new ParsedPointInfo(modelId, logicalId, text)))
            {
                orderedContentIds.Add(modelId);
            }
        }

        if (orderedContentIds.Count == 0)
        {
            return [];
        }

        var childrenByParent = new Dictionary<string, List<(uint SrcOrd, string DestId)>>(StringComparer.OrdinalIgnoreCase);
        var hasContentParent = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        XElement? cxnLst = Child(root, "cxnLst");
        if (cxnLst is not null)
        {
            foreach (XElement cxn in Children(cxnLst, "cxn"))
            {
                string? cxnType = (string?)cxn.Attribute("type");
                if (!string.IsNullOrEmpty(cxnType) &&
                    !string.Equals(cxnType, "parOf", StringComparison.Ordinal))
                {
                    continue;
                }

                string? srcId = (string?)cxn.Attribute("srcId");
                string? destId = (string?)cxn.Attribute("destId");
                if (string.IsNullOrEmpty(srcId) || string.IsNullOrEmpty(destId) || !pointInfos.ContainsKey(destId))
                {
                    continue;
                }

                uint srcOrd = uint.TryParse((string?)cxn.Attribute("srcOrd"), NumberStyles.Integer, CultureInfo.InvariantCulture, out uint parsedOrd)
                    ? parsedOrd
                    : uint.MaxValue;

                if (!childrenByParent.TryGetValue(srcId, out List<(uint SrcOrd, string DestId)>? list))
                {
                    list = [];
                    childrenByParent[srcId] = list;
                }

                list.Add((srcOrd, destId));

                if (pointInfos.ContainsKey(srcId))
                {
                    hasContentParent.Add(destId);
                }
            }
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rootNodes = new List<SmartArtNode>();

        if (docModelId is not null &&
            childrenByParent.TryGetValue(docModelId, out List<(uint SrcOrd, string DestId)>? docChildren))
        {
            docChildren.Sort(static (a, b) => a.SrcOrd.CompareTo(b.SrcOrd));
            for (int i = 0; i < docChildren.Count; i++)
            {
                string childId = docChildren[i].DestId;
                if (visited.Add(childId))
                {
                    rootNodes.Add(BuildNodeSubtree(childId, pointInfos, childrenByParent, visited));
                }
            }
        }

        for (int i = 0; i < orderedContentIds.Count; i++)
        {
            string candidateId = orderedContentIds[i];
            if (!hasContentParent.Contains(candidateId) && visited.Add(candidateId))
            {
                rootNodes.Add(BuildNodeSubtree(candidateId, pointInfos, childrenByParent, visited));
            }
        }

        return rootNodes;
    }

    /// <summary>
    /// Updates the text of the content node at zero-based <paramref name="nodeIndex"/> inside <paramref name="dataDoc"/>.
    /// </summary>
    /// <param name="dataDoc">The SmartArt <c>dgm:dataModel</c> XML document to update.</param>
    /// <param name="nodeIndex">Zero-based index of the content node in document order.</param>
    /// <param name="newText">The replacement text for the node.</param>
    /// <returns><see langword="true"/> if the node was found and updated; otherwise <see langword="false"/>.</returns>
    public static bool UpdateNodeText(XDocument dataDoc, int nodeIndex, string newText) =>
        UpdateNodeText(dataDoc, drawingDoc: null, nodeIndex, newText);

    /// <summary>
    /// Updates the text of the content node at zero-based <paramref name="nodeIndex"/> inside
    /// <paramref name="dataDoc"/> and, when supplied, updates the corresponding fallback shape in <paramref name="drawingDoc"/>.
    /// </summary>
    /// <param name="dataDoc">The SmartArt <c>dgm:dataModel</c> XML document to update.</param>
    /// <param name="drawingDoc">Optional SmartArt <c>dsp:drawing</c> XML document to keep synchronized.</param>
    /// <param name="nodeIndex">Zero-based index of the content node in document order.</param>
    /// <param name="newText">The replacement text for the node.</param>
    /// <returns><see langword="true"/> if the node was found and updated; otherwise <see langword="false"/>.</returns>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="dataDoc"/> or <paramref name="newText"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidDataException">Thrown when <paramref name="dataDoc"/> does not have a <c>dataModel</c> root.</exception>
    public static bool UpdateNodeText(XDocument dataDoc, XDocument? drawingDoc, int nodeIndex, string newText)
    {
        ArgumentNullException.ThrowIfNull(dataDoc);
        ArgumentNullException.ThrowIfNull(newText);

        XElement root = ValidateDataModelRoot(dataDoc);
        if (nodeIndex < 0)
        {
            return false;
        }

        XElement? ptLst = Child(root, "ptLst");
        if (ptLst is null)
        {
            return false;
        }

        var contentPoints = new List<XElement>();
        foreach (XElement pt in Children(ptLst, "pt"))
        {
            if (IsContentPointType((string?)pt.Attribute("type")))
            {
                contentPoints.Add(pt);
            }
        }

        if (nodeIndex >= contentPoints.Count)
        {
            return false;
        }

        string safeText = OoxmlXmlSecurity.StripInvalidXmlChars(newText);
        XElement targetPoint = contentPoints[nodeIndex];
        XElement? textContainer = Child(targetPoint, "t");
        if (textContainer is null)
        {
            textContainer = new XElement(Dgm + "t",
                new XElement(A + "bodyPr"),
                new XElement(A + "lstStyle"));
            targetPoint.Add(textContainer);
        }

        ReplaceTextBodyParagraphs(textContainer, safeText);

        string? targetModelId = (string?)targetPoint.Attribute("modelId");
        if (drawingDoc?.Root is not null && !string.IsNullOrEmpty(targetModelId))
        {
            foreach (XElement el in drawingDoc.Root.Descendants())
            {
                if (!string.Equals(el.Name.LocalName, "sp", StringComparison.Ordinal))
                {
                    continue;
                }

                string? spModelId = (string?)el.Attribute("modelId");
                if (!string.Equals(spModelId, targetModelId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                XElement? txBody = Child(el, "txBody");
                if (txBody is not null)
                {
                    ReplaceTextBodyParagraphs(txBody, safeText);
                }

                break;
            }
        }

        return true;
    }

    /// <summary>
    /// Extracts all non-empty plain-text lines from a SmartArt <c>dgm:dataModel</c> XML document in pre-order traversal.
    /// </summary>
    /// <param name="dataDoc">The loaded <c>dgm:dataModel</c> XML document.</param>
    /// <returns>An ordered list of non-empty text lines across all diagram nodes.</returns>
    public static IReadOnlyList<string> ExtractPlainTextLines(XDocument dataDoc)
    {
        ArgumentNullException.ThrowIfNull(dataDoc);
        IReadOnlyList<SmartArtNode> nodes = ReadNodes(dataDoc);
        var lines = new List<string>();
        CollectPlainTextLines(nodes, lines);
        return lines;
    }

    internal static List<XElement> BuildDrawingParagraphs(string text, string? textColorHex)
    {
        string safeText = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        string[] lines = safeText.Split(LineSeparators, StringSplitOptions.None);
        var paragraphs = new List<XElement>(lines.Length);

        for (int i = 0; i < lines.Length; i++)
        {
            var rPr = new XElement(A + "rPr",
                new XAttribute("lang", "en-US"),
                new XAttribute("sz", "1200"),
                new XAttribute("b", "1"));
            if (!string.IsNullOrEmpty(textColorHex))
            {
                rPr.Add(new XElement(A + "solidFill",
                    new XElement(A + "srgbClr", new XAttribute("val", textColorHex))));
            }

            var p = new XElement(A + "p",
                new XElement(A + "pPr", new XAttribute("algn", "ctr")),
                new XElement(A + "r",
                    rPr,
                    new XElement(A + "t", lines[i])));

            paragraphs.Add(p);
        }

        return paragraphs;
    }

    private static void FlattenNodes(
        IReadOnlyList<SmartArtNode> nodes,
        string parentModelId,
        int depth,
        List<FlattenedSmartArtNode> target,
        HashSet<string> usedModelIds,
        ref int nodeCounter)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            SmartArtNode? node = nodes[i];
            if (node is null)
            {
                throw new ArgumentException("SmartArt diagram nodes cannot contain null entries.", nameof(nodes));
            }

            int globalIndex = nodeCounter++;
            string logicalId = node.Id ?? string.Empty;
            string modelId = ResolveSchemaModelId(logicalId, globalIndex + 1, usedModelIds);
            string text = node.Text ?? string.Empty;

            target.Add(new FlattenedSmartArtNode(
                modelId,
                logicalId,
                text,
                parentModelId,
                depth,
                i,
                globalIndex));

            if (node.Children is { Count: > 0 })
            {
                FlattenNodes(node.Children, modelId, depth + 1, target, usedModelIds, ref nodeCounter);
            }
        }
    }

    private static XDocument BuildDataDocument(
        SmartArtLayoutDescriptor descriptor,
        List<FlattenedSmartArtNode> nodes)
    {
        var ptLst = new XElement(Dgm + "ptLst",
            new XElement(Dgm + "pt",
                new XAttribute("modelId", DocumentRootModelId),
                new XAttribute("type", "doc"),
                new XElement(Dgm + "prSet",
                    new XAttribute("loTypeId", descriptor.UniqueId),
                    new XAttribute("loCatId", descriptor.CategoryId),
                    new XAttribute("qsTypeId", SmartArtLayoutTemplates.QuickStyleUniqueId),
                    new XAttribute("qsCatId", SmartArtLayoutTemplates.QuickStyleCategoryId),
                    new XAttribute("csTypeId", SmartArtLayoutTemplates.ColorsUniqueId),
                    new XAttribute("csCatId", SmartArtLayoutTemplates.ColorsCategoryId))));

        var cxnLst = new XElement(Dgm + "cxnLst");

        for (int i = 0; i < nodes.Count; i++)
        {
            FlattenedSmartArtNode item = nodes[i];
            var prSet = new XElement(Dgm + "prSet");
            if (!string.IsNullOrEmpty(item.LogicalId) &&
                !string.Equals(item.LogicalId, item.ModelId, StringComparison.Ordinal))
            {
                prSet.Add(new XAttribute("presName", OoxmlXmlSecurity.StripInvalidXmlChars(item.LogicalId)));
            }

            var tEl = new XElement(Dgm + "t",
                new XElement(A + "bodyPr"),
                new XElement(A + "lstStyle"));

            string safeText = OoxmlXmlSecurity.StripInvalidXmlChars(item.Text);
            string[] lines = safeText.Split(LineSeparators, StringSplitOptions.None);
            for (int l = 0; l < lines.Length; l++)
            {
                tEl.Add(new XElement(A + "p",
                    new XElement(A + "r",
                        new XElement(A + "rPr", new XAttribute("lang", "en-US")),
                        new XElement(A + "t", lines[l]))));
            }

            ptLst.Add(new XElement(Dgm + "pt",
                new XAttribute("modelId", item.ModelId),
                prSet,
                tEl));

            string cxnModelId = string.Create(
                CultureInfo.InvariantCulture,
                $"{{10000001-0000-4000-8000-{(i + 1):X12}}}");

            cxnLst.Add(new XElement(Dgm + "cxn",
                new XAttribute("modelId", cxnModelId),
                new XAttribute("type", "parOf"),
                new XAttribute("srcId", item.ParentModelId),
                new XAttribute("destId", item.ModelId),
                new XAttribute("srcOrd", item.ChildOrdinal.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("destOrd", "0")));
        }

        var root = new XElement(Dgm + "dataModel",
            new XAttribute(XNamespace.Xmlns + "dgm", Dgm.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", A.NamespaceName),
            ptLst,
            cxnLst);

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static SmartArtNode BuildNodeSubtree(
        string modelId,
        Dictionary<string, ParsedPointInfo> pointInfos,
        Dictionary<string, List<(uint SrcOrd, string DestId)>> childrenByParent,
        HashSet<string> visited)
    {
        ParsedPointInfo info = pointInfos[modelId];
        List<SmartArtNode>? children = null;

        if (childrenByParent.TryGetValue(modelId, out List<(uint SrcOrd, string DestId)>? childEdges) &&
            childEdges.Count > 0)
        {
            childEdges.Sort(static (a, b) => a.SrcOrd.CompareTo(b.SrcOrd));
            children = new List<SmartArtNode>(childEdges.Count);
            for (int i = 0; i < childEdges.Count; i++)
            {
                string childId = childEdges[i].DestId;
                if (visited.Add(childId))
                {
                    children.Add(BuildNodeSubtree(childId, pointInfos, childrenByParent, visited));
                }
            }

            if (children.Count == 0)
            {
                children = null;
            }
        }

        return new SmartArtNode(info.LogicalId, info.Text, children);
    }

    private static void ReplaceTextBodyParagraphs(XElement textContainer, string safeText)
    {
        List<XElement> existingParagraphs = Children(textContainer, "p");
        XElement? templatePPr = existingParagraphs.Count > 0
            ? CloneIfPresent(Child(existingParagraphs[0], "pPr"))
            : null;
        XElement? templateRPr = existingParagraphs.Count > 0
            ? CloneIfPresent(Child(Child(existingParagraphs[0], "r"), "rPr"))
            : null;

        for (int i = 0; i < existingParagraphs.Count; i++)
        {
            existingParagraphs[i].Remove();
        }

        string[] lines = safeText.Split(LineSeparators, StringSplitOptions.None);
        for (int i = 0; i < lines.Length; i++)
        {
            var p = new XElement(A + "p");
            if (templatePPr is not null)
            {
                p.Add(new XElement(templatePPr));
            }

            var r = new XElement(A + "r");
            if (templateRPr is not null)
            {
                r.Add(new XElement(templateRPr));
            }
            else
            {
                r.Add(new XElement(A + "rPr", new XAttribute("lang", "en-US")));
            }

            r.Add(new XElement(A + "t", lines[i]));
            p.Add(r);
            textContainer.Add(p);
        }
    }

    private static void CollectPlainTextLines(IReadOnlyList<SmartArtNode> nodes, List<string> lines)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            SmartArtNode node = nodes[i];
            if (!string.IsNullOrWhiteSpace(node.Text))
            {
                string[] split = node.Text.Split(LineSeparators, StringSplitOptions.None);
                for (int s = 0; s < split.Length; s++)
                {
                    if (!string.IsNullOrWhiteSpace(split[s]))
                    {
                        lines.Add(split[s]);
                    }
                }
            }

            if (node.Children is { Count: > 0 })
            {
                CollectPlainTextLines(node.Children, lines);
            }
        }
    }

    private static string ResolveSchemaModelId(string logicalId, int ordinal, HashSet<string> usedModelIds)
    {
        if (IsSchemaValidModelId(logicalId) && usedModelIds.Add(logicalId))
        {
            return logicalId;
        }

        int attempt = ordinal;
        while (true)
        {
            string generated = string.Create(
                CultureInfo.InvariantCulture,
                $"{{00000001-0000-4000-8000-{attempt:X12}}}");
            if (usedModelIds.Add(generated))
            {
                return generated;
            }

            attempt++;
        }
    }

    private static bool IsSchemaValidModelId(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
        {
            return true;
        }

        // ECMA-376 ST_Guid: "{XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX}" (uppercase hex digits).
        if (value.Length != 38 || value[0] != '{' || value[37] != '}')
        {
            return false;
        }

        for (int i = 1; i < 37; i++)
        {
            char c = value[i];
            if (i is 9 or 14 or 19 or 24)
            {
                if (c != '-')
                {
                    return false;
                }
            }
            else if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')))
            {
                return false;
            }
        }

        return true;
    }

    private static string ResolveLogicalId(XElement pt, string modelId)
    {
        string? presName = (string?)Child(pt, "prSet")?.Attribute("presName");
        return !string.IsNullOrEmpty(presName) ? presName : modelId;
    }

    private static bool IsContentPointType(string? ptType) =>
        string.IsNullOrEmpty(ptType) ||
        string.Equals(ptType, "node", StringComparison.Ordinal) ||
        string.Equals(ptType, "asst", StringComparison.Ordinal);

    private static XElement ValidateDataModelRoot(XDocument dataDoc)
    {
        XElement root = dataDoc.Root
            ?? throw new InvalidDataException("SmartArt data XML document is missing a root element.");

        if (!string.Equals(root.Name.LocalName, "dataModel", StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Expected <dataModel> root element, but found <{root.Name.LocalName}>.");
        }

        return root;
    }

    private static string ExtractTextBody(XElement? textContainer)
    {
        if (textContainer is null)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        bool firstParagraph = true;
        foreach (XElement p in Children(textContainer, "p"))
        {
            if (!firstParagraph)
            {
                sb.Append('\n');
            }

            firstParagraph = false;
            foreach (XElement child in p.Elements())
            {
                if (string.Equals(child.Name.LocalName, "r", StringComparison.Ordinal) ||
                    string.Equals(child.Name.LocalName, "fld", StringComparison.Ordinal))
                {
                    XElement? t = Child(child, "t");
                    if (t is not null)
                    {
                        sb.Append(t.Value);
                    }
                }
                else if (string.Equals(child.Name.LocalName, "br", StringComparison.Ordinal))
                {
                    sb.Append('\n');
                }
            }
        }

        return sb.ToString();
    }

    private static XElement? CloneIfPresent(XElement? element) =>
        element is null ? null : new XElement(element);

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

    private readonly record struct ParsedPointInfo(
        string ModelId,
        string LogicalId,
        string Text);
}
