using System;
using System.IO;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Html;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Converts an HTML5 + CSS3 markup string directly into a PDF 1.4–2.0 document using the pure-managed
    /// composable PDF layout engine (zero Chromium or external dependencies).
    /// </summary>
    public static byte[] ConvertHtmlToPdf(string html, HtmlToPdfOptions? options = null) =>
        MorionPdf.ConvertHtmlToPdf(html, options);

    /// <summary>
    /// Reads an HTML5 + CSS3 stream (UTF-8) and converts it into an in-memory PDF document.
    /// </summary>
    public static byte[] ConvertHtmlToPdf(Stream htmlStream, HtmlToPdfOptions? options = null) =>
        MorionPdf.ConvertHtmlToPdf(htmlStream, options);

    /// <summary>
    /// Reads an HTML5 file from disk (automatically setting <see cref="HtmlToPdfOptions.BaseDirectory"/> when unset)
    /// and converts it into an in-memory PDF document.
    /// </summary>
    public static byte[] ConvertHtmlFileToPdf(string htmlPath, HtmlToPdfOptions? options = null) =>
        MorionPdf.ConvertHtmlFileToPdf(htmlPath, options);

    /// <summary>
    /// Converts an HTML5 + CSS3 markup string and saves the generated PDF to <paramref name="outputPdfPath"/>.
    /// </summary>
    public static void SaveHtmlAsPdf(string html, string outputPdfPath, HtmlToPdfOptions? options = null) =>
        MorionPdf.SaveHtmlAsPdf(html, outputPdfPath, options);

    /// <summary>
    /// Reads an HTML5 file from <paramref name="inputHtmlPath"/> and saves the generated PDF to <paramref name="outputPdfPath"/>.
    /// </summary>
    public static void SaveHtmlFileAsPdf(string inputHtmlPath, string outputPdfPath, HtmlToPdfOptions? options = null) =>
        MorionPdf.SaveHtmlFileAsPdf(inputHtmlPath, outputPdfPath, options);
}
