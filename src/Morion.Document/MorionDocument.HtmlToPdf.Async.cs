using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Html;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Asynchronously converts an HTML5 + CSS3 markup string into an in-memory PDF document.</summary>
    public static Task<byte[]> ConvertHtmlToPdfAsync(
        string html,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default) =>
        MorionPdf.ConvertHtmlToPdfAsync(html, options, cancellationToken);

    /// <summary>Asynchronously converts an HTML5 + CSS3 UTF-8 stream into an in-memory PDF document.</summary>
    public static Task<byte[]> ConvertHtmlToPdfAsync(
        Stream htmlStream,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default) =>
        MorionPdf.ConvertHtmlToPdfAsync(htmlStream, options, cancellationToken);

    /// <summary>Asynchronously reads an HTML5 file from disk and converts it into an in-memory PDF document.</summary>
    public static Task<byte[]> ConvertHtmlFileToPdfAsync(
        string htmlPath,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default) =>
        MorionPdf.ConvertHtmlFileToPdfAsync(htmlPath, options, cancellationToken);

    /// <summary>Asynchronously converts an HTML5 + CSS3 string and writes the generated PDF to <paramref name="outputPdfPath"/>.</summary>
    public static Task SaveHtmlAsPdfAsync(
        string html,
        string outputPdfPath,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default) =>
        MorionPdf.SaveHtmlAsPdfAsync(html, outputPdfPath, options, cancellationToken);

    /// <summary>Asynchronously reads an HTML5 file from <paramref name="inputHtmlPath"/> and saves the generated PDF to <paramref name="outputPdfPath"/>.</summary>
    public static Task SaveHtmlFileAsPdfAsync(
        string inputHtmlPath,
        string outputPdfPath,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default) =>
        MorionPdf.SaveHtmlFileAsPdfAsync(inputHtmlPath, outputPdfPath, options, cancellationToken);
}
