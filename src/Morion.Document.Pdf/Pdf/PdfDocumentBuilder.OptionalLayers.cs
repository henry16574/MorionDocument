using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf;

public sealed partial class PdfDocumentBuilder
{
    private readonly List<PdfOptionalLayerDefinition> _optionalLayers = [];

    internal IReadOnlyList<PdfOptionalLayerDefinition> OptionalLayers => _optionalLayers;

    /// <summary>
    /// Defines an ISO 32000 Optional Content Group (OCG layer) on this document so composable layout subtrees
    /// can target <c>container.OptionalLayer(id)</c> and PDF viewers can toggle layer visibility independently.
    /// </summary>
    public PdfDocumentBuilder DefineLayer(
        string id,
        string name,
        bool visibleByDefault = true,
        bool printable = true,
        bool exportable = true,
        string intent = "View")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        string trimmedId = id.Trim();
        for (int i = 0; i < _optionalLayers.Count; i++)
        {
            if (string.Equals(_optionalLayers[i].Id, trimmedId, StringComparison.Ordinal))
                throw new ArgumentException($"Optional layer id '{trimmedId}' is already defined.", nameof(id));
        }

        _optionalLayers.Add(new PdfOptionalLayerDefinition(
            trimmedId,
            name.Trim(),
            visibleByDefault,
            printable,
            exportable,
            string.IsNullOrWhiteSpace(intent) ? "View" : intent.Trim()));
        return this;
    }
}
