using System;

namespace Morion.Document.Pdf.Layout;

public sealed partial class PdfLayoutContainer
{
    /// <summary>
    /// Associates the enclosed layout subtree with the Optional Content Group (OCG layer) registered via
    /// <see cref="PdfDocumentBuilder.DefineLayer"/> matching <paramref name="layerId"/>.
    /// </summary>
    public PdfLayoutContainer OptionalLayer(string layerId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(layerId);
        return WrapChainNode(new PdfOptionalLayerNode(layerId.Trim()));
    }
}
