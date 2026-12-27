using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;

namespace Morion.Document;

public static partial class MorionDocument
{
    #region PDF to Word (.docx)

    /// <summary>
    /// Converts a PDF file on disk into an editable Word (<c>.docx</c>) package in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.docx</c> package bytes.</returns>
    public static byte[] ConvertPdfToWord(string pdfPath, PdfToWordOptions? options = null) =>
        PdfToWordConverter.Convert(pdfPath, options);

    /// <summary>
    /// Converts an in-memory PDF byte array into an editable Word (<c>.docx</c>) package.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.docx</c> package bytes.</returns>
    public static byte[] ConvertPdfToWord(byte[] pdfBytes, PdfToWordOptions? options = null) =>
        PdfToWordConverter.Convert(pdfBytes, options);

    /// <summary>
    /// Converts a readable PDF stream into an editable Word (<c>.docx</c>) package.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.docx</c> package bytes.</returns>
    public static byte[] ConvertPdfToWord(Stream pdfStream, PdfToWordOptions? options = null) =>
        PdfToWordConverter.Convert(pdfStream, options);

    /// <summary>
    /// Converts a PDF file on disk and writes the resulting editable Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC <c>.xml</c>)
    /// to <paramref name="outputDocxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputDocxPath">Destination Word file path.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    public static void SavePdfAsWord(string inputPdfPath, string outputDocxPath, PdfToWordOptions? options = null) =>
        PdfToWordConverter.SaveAsWord(inputPdfPath, outputDocxPath, options);

    /// <summary>
    /// Asynchronously converts a PDF file on disk into an editable Word (<c>.docx</c>) package in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.docx</c> package bytes.</returns>
    public static async Task<byte[]> ConvertPdfToWordAsync(
        string pdfPath,
        PdfToWordOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] pdfBytes = await File.ReadAllBytesAsync(pdfPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return PdfToWordConverter.Convert(pdfBytes, options);
    }

    /// <summary>
    /// Asynchronously converts an in-memory PDF byte array into an editable Word (<c>.docx</c>) package.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.docx</c> package bytes.</returns>
    public static Task<byte[]> ConvertPdfToWordAsync(
        byte[] pdfBytes,
        PdfToWordOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<byte[]>(cancellationToken);
        }

        return Task.FromResult(PdfToWordConverter.Convert(pdfBytes, options));
    }

    /// <summary>
    /// Asynchronously converts a readable PDF stream into an editable Word (<c>.docx</c>) package.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.docx</c> package bytes.</returns>
    public static async Task<byte[]> ConvertPdfToWordAsync(
        Stream pdfStream,
        PdfToWordOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfStream);
        byte[] pdfBytes = await ReadPdfReverseStreamAsync(pdfStream, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return PdfToWordConverter.Convert(pdfBytes, options);
    }

    /// <summary>
    /// Asynchronously converts a PDF file on disk and writes the resulting editable Word (<c>.docx</c>) file to <paramref name="outputDocxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputDocxPath">Destination Word (<c>.docx</c>) file path.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    public static async Task SavePdfAsWordAsync(
        string inputPdfPath,
        string outputDocxPath,
        PdfToWordOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDocxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputDocxPath);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] docxBytes = await ConvertPdfToWordAsync(inputPdfPath, options, cancellationToken).ConfigureAwait(false);
        await WritePdfReverseOutputAsync(outputDocxPath, docxBytes, cancellationToken).ConfigureAwait(false);
    }

    #endregion

    #region PDF to PowerPoint (.pptx)

    /// <summary>
    /// Converts a PDF file on disk into an editable PowerPoint (<c>.pptx</c>) presentation in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.pptx</c> package bytes.</returns>
    public static byte[] ConvertPdfToPresentation(string pdfPath, PdfToPresentationOptions? options = null) =>
        PdfToPresentationConverter.Convert(pdfPath, options);

    /// <summary>
    /// Converts an in-memory PDF byte array into an editable PowerPoint (<c>.pptx</c>) presentation.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.pptx</c> package bytes.</returns>
    public static byte[] ConvertPdfToPresentation(byte[] pdfBytes, PdfToPresentationOptions? options = null) =>
        PdfToPresentationConverter.Convert(pdfBytes, options);

    /// <summary>
    /// Converts a readable PDF stream into an editable PowerPoint (<c>.pptx</c>) presentation.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.pptx</c> package bytes.</returns>
    public static byte[] ConvertPdfToPresentation(Stream pdfStream, PdfToPresentationOptions? options = null) =>
        PdfToPresentationConverter.Convert(pdfStream, options);

    /// <summary>
    /// Converts a PDF file on disk and writes the resulting editable PowerPoint presentation
    /// (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, or <c>.sldx</c>) to <paramref name="outputPptxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputPptxPath">Destination PowerPoint file path.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    public static void SavePdfAsPresentation(string inputPdfPath, string outputPptxPath, PdfToPresentationOptions? options = null) =>
        PdfToPresentationConverter.SaveAsPresentation(inputPdfPath, outputPptxPath, options);

    /// <summary>
    /// Asynchronously converts a PDF file on disk into an editable PowerPoint (<c>.pptx</c>) presentation in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.pptx</c> package bytes.</returns>
    public static async Task<byte[]> ConvertPdfToPresentationAsync(
        string pdfPath,
        PdfToPresentationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] pdfBytes = await File.ReadAllBytesAsync(pdfPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return PdfToPresentationConverter.Convert(pdfBytes, options);
    }

    /// <summary>
    /// Asynchronously converts an in-memory PDF byte array into an editable PowerPoint (<c>.pptx</c>) presentation.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.pptx</c> package bytes.</returns>
    public static Task<byte[]> ConvertPdfToPresentationAsync(
        byte[] pdfBytes,
        PdfToPresentationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<byte[]>(cancellationToken);
        }

        return Task.FromResult(PdfToPresentationConverter.Convert(pdfBytes, options));
    }

    /// <summary>
    /// Asynchronously converts a readable PDF stream into an editable PowerPoint (<c>.pptx</c>) presentation.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.pptx</c> package bytes.</returns>
    public static async Task<byte[]> ConvertPdfToPresentationAsync(
        Stream pdfStream,
        PdfToPresentationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfStream);
        byte[] pdfBytes = await ReadPdfReverseStreamAsync(pdfStream, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return PdfToPresentationConverter.Convert(pdfBytes, options);
    }

    /// <summary>
    /// Asynchronously converts a PDF file on disk and writes the resulting editable PowerPoint (<c>.pptx</c>) presentation
    /// to <paramref name="outputPptxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputPptxPath">Destination PowerPoint (<c>.pptx</c>) file path.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    public static async Task SavePdfAsPresentationAsync(
        string inputPdfPath,
        string outputPptxPath,
        PdfToPresentationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPptxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPptxPath);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] pptxBytes = await ConvertPdfToPresentationAsync(inputPdfPath, options, cancellationToken).ConfigureAwait(false);
        await WritePdfReverseOutputAsync(outputPptxPath, pptxBytes, cancellationToken).ConfigureAwait(false);
    }

    #endregion

    #region PDF to Excel (.xlsx)

    /// <summary>
    /// Converts a PDF file on disk into an editable Excel (<c>.xlsx</c>) workbook in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.xlsx</c> package bytes.</returns>
    public static byte[] ConvertPdfToWorkbook(string pdfPath, PdfToWorkbookOptions? options = null) =>
        PdfToWorkbookConverter.Convert(pdfPath, options);

    /// <summary>
    /// Converts an in-memory PDF byte array into an editable Excel (<c>.xlsx</c>) workbook.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.xlsx</c> package bytes.</returns>
    public static byte[] ConvertPdfToWorkbook(byte[] pdfBytes, PdfToWorkbookOptions? options = null) =>
        PdfToWorkbookConverter.Convert(pdfBytes, options);

    /// <summary>
    /// Converts a readable PDF stream into an editable Excel (<c>.xlsx</c>) workbook.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <returns>The reconstructed <c>.xlsx</c> package bytes.</returns>
    public static byte[] ConvertPdfToWorkbook(Stream pdfStream, PdfToWorkbookOptions? options = null) =>
        PdfToWorkbookConverter.Convert(pdfStream, options);

    /// <summary>
    /// Converts a PDF file on disk and writes the resulting editable Excel workbook (<c>.xlsx</c> or <c>.xltx</c>)
    /// to <paramref name="outputXlsxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputXlsxPath">Destination Excel workbook path.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    public static void SavePdfAsWorkbook(string inputPdfPath, string outputXlsxPath, PdfToWorkbookOptions? options = null) =>
        PdfToWorkbookConverter.SaveAsWorkbook(inputPdfPath, outputXlsxPath, options);

    /// <summary>
    /// Asynchronously converts a PDF file on disk into an editable Excel (<c>.xlsx</c>) workbook in memory.
    /// </summary>
    /// <param name="pdfPath">Path to the source PDF file.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.xlsx</c> package bytes.</returns>
    public static async Task<byte[]> ConvertPdfToWorkbookAsync(
        string pdfPath,
        PdfToWorkbookOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] pdfBytes = await File.ReadAllBytesAsync(pdfPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return PdfToWorkbookConverter.Convert(pdfBytes, options);
    }

    /// <summary>
    /// Asynchronously converts an in-memory PDF byte array into an editable Excel (<c>.xlsx</c>) workbook.
    /// </summary>
    /// <param name="pdfBytes">Raw bytes of the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.xlsx</c> package bytes.</returns>
    public static Task<byte[]> ConvertPdfToWorkbookAsync(
        byte[] pdfBytes,
        PdfToWorkbookOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<byte[]>(cancellationToken);
        }

        return Task.FromResult(PdfToWorkbookConverter.Convert(pdfBytes, options));
    }

    /// <summary>
    /// Asynchronously converts a readable PDF stream into an editable Excel (<c>.xlsx</c>) workbook.
    /// </summary>
    /// <param name="pdfStream">Readable stream containing the source PDF document.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    /// <returns>A task returning the reconstructed <c>.xlsx</c> package bytes.</returns>
    public static async Task<byte[]> ConvertPdfToWorkbookAsync(
        Stream pdfStream,
        PdfToWorkbookOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfStream);
        byte[] pdfBytes = await ReadPdfReverseStreamAsync(pdfStream, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        return PdfToWorkbookConverter.Convert(pdfBytes, options);
    }

    /// <summary>
    /// Asynchronously converts a PDF file on disk and writes the resulting editable Excel (<c>.xlsx</c>) workbook
    /// to <paramref name="outputXlsxPath"/>.
    /// </summary>
    /// <param name="inputPdfPath">Path to the source PDF file.</param>
    /// <param name="outputXlsxPath">Destination Excel (<c>.xlsx</c>) file path.</param>
    /// <param name="options">Optional conversion settings (including decryption credentials).</param>
    /// <param name="cancellationToken">Token used to cancel the asynchronous operation.</param>
    public static async Task SavePdfAsWorkbookAsync(
        string inputPdfPath,
        string outputXlsxPath,
        PdfToWorkbookOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputXlsxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputXlsxPath);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] xlsxBytes = await ConvertPdfToWorkbookAsync(inputPdfPath, options, cancellationToken).ConfigureAwait(false);
        await WritePdfReverseOutputAsync(outputXlsxPath, xlsxBytes, cancellationToken).ConfigureAwait(false);
    }

    #endregion

    private static async Task<byte[]> ReadPdfReverseStreamAsync(Stream stream, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> seg) && ms.Position == 0)
        {
            return seg.ToArray();
        }

        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
        return copy.ToArray();
    }

    private static async Task WritePdfReverseOutputAsync(string outputPath, byte[] bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string fullOutput = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await File.WriteAllBytesAsync(fullOutput, bytes, cancellationToken).ConfigureAwait(false);
    }
}
