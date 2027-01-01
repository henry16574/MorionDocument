using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Diagrams;

namespace Morion.Document.Templates;

public sealed partial class WordTemplateEditor
{
    /// <summary>
    /// Updates the text of the 0-based <paramref name="nodeIndex"/> node inside a SmartArt diagram in
    /// <c>word/document.xml</c>, synchronizing both <c>dgm:dataModel</c> and <c>dsp:drawing</c> parts.
    /// </summary>
    public WordTemplateEditor UpdateSmartArtNodeText(
        int nodeIndex,
        string newText,
        int diagramIndex = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(nodeIndex);
        ArgumentOutOfRangeException.ThrowIfNegative(diagramIndex);
        ArgumentNullException.ThrowIfNull(newText);

        XDocument doc = _package.GetRequiredXml(MainPartPath);
        List<XElement> relIdsList = doc.Descendants().Where(e => e.Name.LocalName == "relIds").ToList();
        if (diagramIndex >= relIdsList.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(diagramIndex),
                diagramIndex,
                $"Document contains {relIdsList.Count} SmartArt diagram(s).");
        }

        string? dmRid = (string?)relIdsList[diagramIndex].Attribute(R + "dm");
        if (string.IsNullOrEmpty(dmRid))
        {
            throw new InvalidDataException("SmartArt <dgm:relIds> element is missing r:dm attribute.");
        }

        string relsPath = TemplatePackage.BuildRelsPath(MainPartPath);
        if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? relsDoc) || relsDoc.Root is null)
        {
            throw new InvalidDataException($"Missing relationship part '{relsPath}' for SmartArt diagram.");
        }

        string docDir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
        string? dmTarget = (string?)relsDoc.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), dmRid, StringComparison.Ordinal))
            ?.Attribute("Target");
        if (string.IsNullOrEmpty(dmTarget))
        {
            throw new InvalidDataException($"SmartArt data relationship '{dmRid}' was not found on '{MainPartPath}'.");
        }

        string dataPart = OoxmlPackageValidator.ResolveTargetPath(docDir, dmTarget);
        XDocument dataDoc = _package.GetRequiredXml(dataPart);

        (string? drawingPartPath, XDocument? drawingDoc) = ResolveDiagramDrawingPart(
            dataDoc, dataPart, relsDoc.Root, docDir, diagramIndex);

        bool updated = SmartArtXmlCodec.UpdateNodeText(dataDoc, drawingDoc, nodeIndex, newText);
        if (!updated)
        {
            throw new ArgumentOutOfRangeException(nameof(nodeIndex), nodeIndex, $"SmartArt node index {nodeIndex} was not found.");
        }

        _package.MarkDirty(dataPart);
        if (drawingDoc is not null && !string.IsNullOrEmpty(drawingPartPath))
        {
            _package.MarkDirty(drawingPartPath);
        }

        return this;
    }

    private (string? PartPath, XDocument? Doc) ResolveDiagramDrawingPart(
        XDocument dataDoc,
        string dataPartPath,
        XElement relsRoot,
        string docDir,
        int fallbackIndex)
    {
        var relMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var drawingParts = new List<string>();
        foreach (XElement rel in relsRoot.Elements())
        {
            if (rel.Name.LocalName != "Relationship") continue;
            if (string.Equals((string?)rel.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) continue;
            string? id = (string?)rel.Attribute("Id");
            string? target = (string?)rel.Attribute("Target");
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(target)) continue;

            string resolved = OoxmlPackageValidator.ResolveTargetPath(docDir, target);
            relMap[id] = resolved;
            if (string.Equals((string?)rel.Attribute("Type"), SmartArtXmlCodec.DrawingRelType, StringComparison.Ordinal))
            {
                drawingParts.Add(resolved);
            }
        }

        // 1. Prefer explicit MS-ODRAWXML dsp:dataModelExt/@relId reference when present.
        string? dspRelId = dataDoc.Descendants()
            .Where(e => e.Name.LocalName == "dataModelExt")
            .Select(e => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "relId")?.Value)
            .FirstOrDefault(static id => !string.IsNullOrEmpty(id));
        if (!string.IsNullOrEmpty(dspRelId) &&
            relMap.TryGetValue(dspRelId, out string? linkedPath) &&
            _package.XmlParts.TryGetValue(linkedPath, out XDocument? linkedDoc))
        {
            return (linkedPath, linkedDoc);
        }

        // 2. Match sibling numbered part (e.g. word/diagrams/data2.xml -> word/diagrams/drawing2.xml).
        string fileName = Path.GetFileName(dataPartPath);
        if (fileName.StartsWith("data", StringComparison.OrdinalIgnoreCase))
        {
            string dir = Path.GetDirectoryName(dataPartPath)?.Replace('\\', '/') ?? string.Empty;
            string siblingName = "drawing" + fileName[4..];
            string siblingPath = string.IsNullOrEmpty(dir) ? siblingName : $"{dir}/{siblingName}";
            if (_package.XmlParts.TryGetValue(siblingPath, out XDocument? siblingDoc))
            {
                return (siblingPath, siblingDoc);
            }
        }

        // 3. Deterministic fallback by sorted drawing part index, avoiding drawing parts that belong to another numbered data part.
        drawingParts.Sort(StringComparer.OrdinalIgnoreCase);
        if (fallbackIndex < drawingParts.Count)
        {
            string candidatePath = drawingParts[fallbackIndex];
            string candidateName = Path.GetFileName(candidatePath);
            if (candidateName.StartsWith("drawing", StringComparison.OrdinalIgnoreCase))
            {
                string candidateDir = Path.GetDirectoryName(candidatePath)?.Replace('\\', '/') ?? string.Empty;
                string siblingDataName = "data" + candidateName[7..];
                string siblingDataPath = string.IsNullOrEmpty(candidateDir) ? siblingDataName : $"{candidateDir}/{siblingDataName}";
                if (!string.Equals(siblingDataPath, dataPartPath, StringComparison.OrdinalIgnoreCase) &&
                    _package.XmlParts.ContainsKey(siblingDataPath))
                {
                    return (null, null);
                }
            }

            if (_package.XmlParts.TryGetValue(candidatePath, out XDocument? fallbackDoc))
            {
                return (candidatePath, fallbackDoc);
            }
        }

        return (null, null);
    }
}
