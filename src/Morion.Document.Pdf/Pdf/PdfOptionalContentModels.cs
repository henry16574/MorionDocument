namespace Morion.Document.Pdf;

/// <summary>Defines a PDF Optional Content Group (OCG layer) registered on a <see cref="PdfDocumentBuilder"/>.</summary>
/// <param name="Id">Logical identifier referenced by <c>OptionalLayer(layerId)</c> in composable layout containers.</param>
/// <param name="Name">Human-readable layer name displayed in PDF viewer layer panels.</param>
/// <param name="VisibleByDefault">Whether the layer is initially visible (<c>/ON</c>) when opened.</param>
/// <param name="Printable">Whether the layer should print when the user prints the PDF.</param>
/// <param name="Exportable">Whether the layer participates in export operations.</param>
/// <param name="Intent">ISO 32000 OCG intent (<c>View</c> or <c>Design</c>).</param>
public sealed record PdfOptionalLayerDefinition(
    string Id,
    string Name,
    bool VisibleByDefault = true,
    bool Printable = true,
    bool Exportable = true,
    string Intent = "View");

/// <summary>Represents an Optional Content Group (OCG layer) discovered inside an existing PDF document.</summary>
/// <param name="Name">Layer display name from the <c>/OCG /Name</c> entry.</param>
/// <param name="ObjectNumber">Indirect PDF object number of the <c>/OCG</c> dictionary.</param>
/// <param name="IsVisibleByDefault"><see langword="true"/> when the layer is initially active in default viewing state.</param>
/// <param name="Intent">OCG intent name (for example <c>View</c>).</param>
/// <param name="IsLocked"><see langword="true"/> when the layer is listed inside <c>/OCProperties /D /Locked</c>.</param>
public sealed record PdfOptionalLayerInfo(
    string Name,
    int ObjectNumber,
    bool IsVisibleByDefault,
    string Intent,
    bool IsLocked);
