using System.Collections.Generic;
using Morion.Document.Pdf;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Extracts pages matching a range expression such as <c>"1-5, 8, r1, r3-r1, z"</c>.</summary>
    public static byte[] ExtractPdfPages(byte[] pdfBytes, string pageRangeExpression, PdfReadOptions? readOptions = null) =>
        MorionPdf.ExtractPages(pdfBytes, pageRangeExpression, readOptions);

    /// <summary>Extracts pages matching a range expression from a PDF file on disk.</summary>
    public static byte[] ExtractPdfPages(string inputPdfPath, string pageRangeExpression, PdfReadOptions? readOptions = null) =>
        MorionPdf.ExtractPages(inputPdfPath, pageRangeExpression, readOptions);

    /// <summary>Reorganizes an unencrypted PDF into ISO 32000-1 Annex F Linearized (Fast Web View) layout.</summary>
    public static byte[] LinearizePdf(byte[] pdfBytes, PdfReadOptions? readOptions = null) =>
        MorionPdf.Linearize(pdfBytes, readOptions);

    /// <summary>Reorganizes a PDF file on disk into Linearized layout and saves it to <paramref name="outputPdfPath"/>.</summary>
    public static void LinearizePdfToFile(string inputPdfPath, string outputPdfPath, PdfReadOptions? readOptions = null) =>
        MorionPdf.SaveLinearized(inputPdfPath, outputPdfPath, readOptions);

    /// <summary>Exports selected (or all) pages of a PDF binary document as standalone SVG 1.1 markup strings.</summary>
    public static IReadOnlyList<string> ExportPdfPagesToSvg(byte[] pdfBytes, IEnumerable<int>? pageNumbers1Based = null, PdfReadOptions? readOptions = null) =>
        MorionPdf.ExportPagesToSvg(pdfBytes, pageNumbers1Based, readOptions);

    /// <summary>Exports pages matching a range expression as standalone SVG 1.1 markup strings.</summary>
    public static IReadOnlyList<string> ExportPdfPagesToSvg(byte[] pdfBytes, string pageRangeExpression, PdfReadOptions? readOptions = null) =>
        MorionPdf.ExportPagesToSvg(pdfBytes, pageRangeExpression, readOptions);

    /// <summary>Exports selected (or all) pages of a PDF file on disk as standalone SVG 1.1 markup strings.</summary>
    public static IReadOnlyList<string> ExportPdfPagesToSvg(string inputPdfPath, IEnumerable<int>? pageNumbers1Based = null, PdfReadOptions? readOptions = null) =>
        MorionPdf.ExportPagesToSvg(inputPdfPath, pageNumbers1Based, readOptions);
}
