using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Asynchronously extracts PDF pages matching a range expression (<c>"1-5, 8, r1, z"</c>).</summary>
    public static Task<byte[]> ExtractPdfPagesAsync(
        byte[] pdfBytes, string pageRangeExpression, PdfReadOptions? readOptions = null, CancellationToken cancellationToken = default) =>
        MorionPdf.ExtractPagesAsync(pdfBytes, pageRangeExpression, readOptions, cancellationToken);

    /// <summary>Asynchronously reorganizes a PDF document into ISO 32000-1 Annex F Linearized (Fast Web View) layout.</summary>
    public static Task<byte[]> LinearizePdfAsync(
        byte[] pdfBytes, PdfReadOptions? readOptions = null, CancellationToken cancellationToken = default) =>
        MorionPdf.LinearizeAsync(pdfBytes, readOptions, cancellationToken);

    /// <summary>Asynchronously exports PDF pages to standalone SVG 1.1 strings.</summary>
    public static Task<IReadOnlyList<string>> ExportPdfPagesToSvgAsync(
        byte[] pdfBytes, IEnumerable<int>? pageNumbers1Based = null, PdfReadOptions? readOptions = null, CancellationToken cancellationToken = default) =>
        MorionPdf.ExportPagesToSvgAsync(pdfBytes, pageNumbers1Based, readOptions, cancellationToken);
}
