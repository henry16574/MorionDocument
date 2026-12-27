using System.IO;
using Morion.Document.Presentation;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Reads a PowerPoint presentation (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>, or Flat OPC XML)
    /// from a file path into a structured, strongly typed <see cref="PresentationReadDocument"/> DOM
    /// with full <c>slide -&gt; slideLayout -&gt; slideMaster</c> placeholder inheritance resolution.
    /// </summary>
    public static PresentationReadDocument ReadPresentation(string path) =>
        MorionPresentation.Read(path);

    /// <summary>
    /// Reads a PowerPoint presentation (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>, or Flat OPC XML)
    /// from an in-memory byte array into a structured <see cref="PresentationReadDocument"/> DOM.
    /// </summary>
    public static PresentationReadDocument ReadPresentation(byte[] bytes) =>
        MorionPresentation.Read(bytes);

    /// <summary>
    /// Reads a PowerPoint presentation (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>, or Flat OPC XML)
    /// from a stream into a structured <see cref="PresentationReadDocument"/> DOM.
    /// </summary>
    public static PresentationReadDocument ReadPresentation(Stream stream) =>
        MorionPresentation.Read(stream);
}
