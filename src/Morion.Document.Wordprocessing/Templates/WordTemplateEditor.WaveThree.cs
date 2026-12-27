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

        XDocument? drawingDoc = null;
        List<string> drawingParts = relsDoc.Root.Elements()
            .Where(e => e.Name.LocalName == "Relationship" &&
                        string.Equals((string?)e.Attribute("Type"), SmartArtXmlCodec.DrawingRelType, StringComparison.Ordinal) &&
                        !string.Equals((string?)e.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase))
            .Select(e => OoxmlPackageValidator.ResolveTargetPath(docDir, (string?)e.Attribute("Target") ?? string.Empty))
            .ToList();
        if (diagramIndex < drawingParts.Count && _package.XmlParts.TryGetValue(drawingParts[diagramIndex], out XDocument? dDoc))
        {
            drawingDoc = dDoc;
        }

        bool updated = SmartArtXmlCodec.UpdateNodeText(dataDoc, drawingDoc, nodeIndex, newText);
        if (!updated)
        {
            throw new ArgumentOutOfRangeException(nameof(nodeIndex), nodeIndex, $"SmartArt node index {nodeIndex} was not found.");
        }

        _package.MarkDirty(dataPart);
        if (drawingDoc is not null && diagramIndex < drawingParts.Count)
        {
            _package.MarkDirty(drawingParts[diagramIndex]);
        }

        return this;
    }
}
