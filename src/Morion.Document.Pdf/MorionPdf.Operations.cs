using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Media;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Pdf;

public static partial class MorionPdf
{
    /// <summary>Merges multiple PDF 1.4–2.0 binary documents in order into a single standalone PDF document.</summary>
    public static byte[] Merge(IEnumerable<byte[]> pdfDocuments, PdfMergeOptions? options = null) =>
        PdfDocumentOperations.Merge(pdfDocuments, options);

    /// <summary>Merges the supplied PDF binary documents in order into a single standalone PDF document.</summary>
    public static byte[] Merge(params ReadOnlySpan<byte[]> pdfDocuments)
    {
        byte[][] copy = new byte[pdfDocuments.Length][];
        pdfDocuments.CopyTo(copy);
        return PdfDocumentOperations.Merge(copy);
    }

    /// <summary>Merges multiple PDF files from disk in order into a single standalone PDF byte array.</summary>
    public static byte[] Merge(IEnumerable<string> inputPaths, PdfMergeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(inputPaths);
        var docs = new List<byte[]>();
        foreach (string path in inputPaths)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            docs.Add(File.ReadAllBytes(path));
        }
        return PdfDocumentOperations.Merge(docs, options);
    }

    /// <summary>Merges multiple PDF files from disk and writes the merged PDF to <paramref name="outputPdfPath"/>.</summary>
    public static void MergeToFile(IEnumerable<string> inputPaths, string outputPdfPath, PdfMergeOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, Merge(inputPaths, options));
    }

    /// <summary>Asynchronously merges multiple PDF binary documents in order into a single standalone PDF document.</summary>
    public static Task<byte[]> MergeAsync(
        IEnumerable<byte[]> pdfDocuments,
        PdfMergeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfDocuments);
        return Task.Run(() => PdfDocumentOperations.Merge(pdfDocuments, options), cancellationToken);
    }

    /// <summary>Asynchronously merges multiple PDF files from disk and writes the result to <paramref name="outputPdfPath"/>.</summary>
    public static async Task MergeToFileAsync(
        IEnumerable<string> inputPaths,
        string outputPdfPath,
        PdfMergeOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputPaths);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        var docs = new List<byte[]>();
        foreach (string path in inputPaths)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            cancellationToken.ThrowIfCancellationRequested();
            docs.Add(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false));
        }
        byte[] merged = PdfDocumentOperations.Merge(docs, options);
        await WriteFileBytesAsync(outputPdfPath, merged, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Splits a PDF document into individual single-page standalone PDF documents.</summary>
    public static IReadOnlyList<byte[]> Split(byte[] pdfBytes, PdfReadOptions? readOptions = null) =>
        PdfDocumentOperations.Split(pdfBytes, pagesPerChunk: 1, readOptions);

    /// <summary>Splits a PDF document into standalone PDF chunks of at most <paramref name="pagesPerChunk"/> pages each.</summary>
    public static IReadOnlyList<byte[]> Split(byte[] pdfBytes, int pagesPerChunk, PdfReadOptions? readOptions = null) =>
        PdfDocumentOperations.Split(pdfBytes, pagesPerChunk, readOptions);

    /// <summary>Splits a PDF file from disk into individual single-page standalone PDF documents.</summary>
    public static IReadOnlyList<byte[]> Split(string inputPdfPath, PdfReadOptions? readOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        return PdfDocumentOperations.Split(File.ReadAllBytes(inputPdfPath), pagesPerChunk: 1, readOptions);
    }

    /// <summary>Extracts the specified 1-based pages into a new standalone PDF document.</summary>
    public static byte[] ExtractPages(byte[] pdfBytes, IEnumerable<int> pageNumbers1Based, PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pageNumbers1Based);
        List<int> list = [.. pageNumbers1Based];
        return PdfDocumentOperations.ExtractPages(pdfBytes, list, readOptions);
    }

    /// <summary>Extracts the specified 1-based pages into a new standalone PDF document.</summary>
    public static byte[] ExtractPages(byte[] pdfBytes, params ReadOnlySpan<int> pageNumbers1Based)
    {
        int[] copy = new int[pageNumbers1Based.Length];
        pageNumbers1Based.CopyTo(copy);
        return PdfDocumentOperations.ExtractPages(pdfBytes, copy);
    }

    /// <summary>Extracts the specified 1-based pages from a PDF file on disk.</summary>
    public static byte[] ExtractPages(string inputPdfPath, IEnumerable<int> pageNumbers1Based, PdfReadOptions? readOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        return ExtractPages(File.ReadAllBytes(inputPdfPath), pageNumbers1Based, readOptions);
    }

    /// <summary>Extracts pages matching a range expression such as <c>"1-5, 8, r1, r3-r1, z"</c>.</summary>
    public static byte[] ExtractPages(byte[] pdfBytes, string pageRangeExpression, PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageRangeExpression);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (doc.PageCount == 0)
            throw new InvalidDataException("Cannot extract pages from a PDF containing zero pages.");
        IReadOnlyList<int> pageNumbers = PdfPageRangeParser.Parse(pageRangeExpression, doc.PageCount);
        return PdfDocumentOperations.ExtractPages(pdfBytes, pageNumbers, readOptions);
    }

    /// <summary>Extracts pages matching a range expression from a PDF file on disk.</summary>
    public static byte[] ExtractPages(string inputPdfPath, string pageRangeExpression, PdfReadOptions? readOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        return ExtractPages(File.ReadAllBytes(inputPdfPath), pageRangeExpression, readOptions);
    }

    /// <summary>Asynchronously extracts PDF pages matching a range expression (<c>"1-5, 8, r1, z"</c>).</summary>
    public static Task<byte[]> ExtractPagesAsync(
        byte[] pdfBytes,
        string pageRangeExpression,
        PdfReadOptions? readOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageRangeExpression);
        return Task.Run(() => ExtractPages(pdfBytes, pageRangeExpression, readOptions), cancellationToken);
    }

    /// <summary>Rotates all pages (or specified 1-based pages) by a multiple of 90 degrees clockwise.</summary>
    public static byte[] RotatePages(
        byte[] pdfBytes,
        int rotationDegrees,
        IEnumerable<int>? pageNumbers1Based = null,
        PdfReadOptions? readOptions = null)
    {
        List<int>? list = pageNumbers1Based is null ? null : [.. pageNumbers1Based];
        return PdfDocumentOperations.RotatePages(pdfBytes, rotationDegrees, list, readOptions);
    }

    /// <summary>Rotates specified 1-based pages (or all pages when empty) by a multiple of 90 degrees clockwise.</summary>
    public static byte[] RotatePages(byte[] pdfBytes, int rotationDegrees, params ReadOnlySpan<int> pageNumbers1Based)
    {
        if (pageNumbers1Based.IsEmpty)
            return PdfDocumentOperations.RotatePages(pdfBytes, rotationDegrees, pageNumbers1Based: null);
        int[] copy = new int[pageNumbers1Based.Length];
        pageNumbers1Based.CopyTo(copy);
        return PdfDocumentOperations.RotatePages(pdfBytes, rotationDegrees, copy);
    }

    /// <summary>Rotates pages of a PDF file on disk and returns the updated PDF bytes.</summary>
    public static byte[] RotatePages(
        string inputPdfPath,
        int rotationDegrees,
        IEnumerable<int>? pageNumbers1Based = null,
        PdfReadOptions? readOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        return RotatePages(File.ReadAllBytes(inputPdfPath), rotationDegrees, pageNumbers1Based, readOptions);
    }

    /// <summary>Reorganizes an unencrypted PDF into ISO 32000-1 Annex F Linearized (Fast Web View) layout.</summary>
    public static byte[] Linearize(byte[] pdfBytes, PdfReadOptions? readOptions = null) =>
        PdfLinearizer.Linearize(pdfBytes, readOptions);

    /// <summary>Linearizes a PDF file on disk and writes the result to <paramref name="outputPdfPath"/>.</summary>
    public static void SaveLinearized(string inputPdfPath, string outputPdfPath, PdfReadOptions? readOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, Linearize(File.ReadAllBytes(inputPdfPath), readOptions));
    }

    /// <summary>Asynchronously linearizes an in-memory PDF document.</summary>
    public static Task<byte[]> LinearizeAsync(
        byte[] pdfBytes,
        PdfReadOptions? readOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        return Task.Run(() => Linearize(pdfBytes, readOptions), cancellationToken);
    }

    /// <summary>Exports selected (or all) pages of a PDF binary document as standalone SVG 1.1 markup strings.</summary>
    public static IReadOnlyList<string> ExportPagesToSvg(
        byte[] pdfBytes,
        IEnumerable<int>? pageNumbers1Based = null,
        PdfReadOptions? readOptions = null) =>
        PdfSvgPageExporter.ExportPages(pdfBytes, pageNumbers1Based, readOptions);

    /// <summary>Exports pages matching a range expression as standalone SVG 1.1 markup strings.</summary>
    public static IReadOnlyList<string> ExportPagesToSvg(
        byte[] pdfBytes,
        string pageRangeExpression,
        PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(pageRangeExpression);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        if (doc.PageCount == 0) return [];
        IReadOnlyList<int> pages = PdfPageRangeParser.Parse(pageRangeExpression, doc.PageCount);
        return PdfSvgPageExporter.ExportPages(pdfBytes, pages, readOptions);
    }

    /// <summary>Exports selected (or all) pages of a PDF file on disk as standalone SVG 1.1 markup strings.</summary>
    public static IReadOnlyList<string> ExportPagesToSvg(
        string inputPdfPath,
        IEnumerable<int>? pageNumbers1Based = null,
        PdfReadOptions? readOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        return ExportPagesToSvg(File.ReadAllBytes(inputPdfPath), pageNumbers1Based, readOptions);
    }

    /// <summary>Exports selected (or all) PDF pages as individual SVG files in <paramref name="outputDirectory"/>.</summary>
    public static IReadOnlyList<string> SavePagesAsSvg(
        byte[] pdfBytes,
        string outputDirectory,
        IEnumerable<int>? pageNumbers1Based = null,
        string fileNamePrefix = "page",
        PdfReadOptions? readOptions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileNamePrefix);
        string safePrefix = ValidateSvgFileNamePrefix(fileNamePrefix);
        IReadOnlyList<string> svgs = ExportPagesToSvg(pdfBytes, pageNumbers1Based, readOptions);
        string fullDir = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullDir);
        string dirWithSep = fullDir.EndsWith(Path.DirectorySeparatorChar)
            ? fullDir
            : fullDir + Path.DirectorySeparatorChar;
        var paths = new List<string>(svgs.Count);
        for (int i = 0; i < svgs.Count; i++)
        {
            string filePath = Path.GetFullPath(Path.Combine(fullDir, $"{safePrefix}-{i + 1}.svg"));
            if (!filePath.StartsWith(dirWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("File name prefix resolves outside the target output directory.", nameof(fileNamePrefix));
            }

            File.WriteAllText(filePath, svgs[i], Encoding.UTF8);
            paths.Add(filePath);
        }
        return paths;
    }

    private static string ValidateSvgFileNamePrefix(string fileNamePrefix)
    {
        string safe = fileNamePrefix.Trim();
        if (safe.Length == 0 ||
            safe.Contains("..", StringComparison.Ordinal) ||
            safe.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            safe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("File name prefix contains invalid path characters.", nameof(fileNamePrefix));
        }

        return safe;
    }

    /// <summary>Asynchronously exports PDF pages to standalone SVG 1.1 strings.</summary>
    public static Task<IReadOnlyList<string>> ExportPagesToSvgAsync(
        byte[] pdfBytes,
        IEnumerable<int>? pageNumbers1Based = null,
        PdfReadOptions? readOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        return Task.Run(() => ExportPagesToSvg(pdfBytes, pageNumbers1Based, readOptions), cancellationToken);
    }

    /// <summary>Stamps pages from <paramref name="overlayPdfBytes"/> on top of <paramref name="targetPdfBytes"/> as Form XObjects.</summary>
    public static byte[] Overlay(
        byte[] targetPdfBytes,
        byte[] overlayPdfBytes,
        PdfPageLayerOptions? options = null,
        PdfReadOptions? targetReadOptions = null,
        PdfReadOptions? overlayReadOptions = null) =>
        PdfOverlayOperations.ApplyPageLayer(targetPdfBytes, overlayPdfBytes, asOverlay: true, options, targetReadOptions, overlayReadOptions);

    /// <summary>Stamps pages from <paramref name="underlayPdfBytes"/> beneath <paramref name="targetPdfBytes"/> page contents.</summary>
    public static byte[] Underlay(
        byte[] targetPdfBytes,
        byte[] underlayPdfBytes,
        PdfPageLayerOptions? options = null,
        PdfReadOptions? targetReadOptions = null,
        PdfReadOptions? underlayReadOptions = null) =>
        PdfOverlayOperations.ApplyPageLayer(targetPdfBytes, underlayPdfBytes, asOverlay: false, options, targetReadOptions, underlayReadOptions);

    /// <summary>Asynchronously stamps <paramref name="overlayPdfBytes"/> on top of <paramref name="targetPdfBytes"/>.</summary>
    public static Task<byte[]> OverlayAsync(
        byte[] targetPdfBytes,
        byte[] overlayPdfBytes,
        PdfPageLayerOptions? options = null,
        PdfReadOptions? targetReadOptions = null,
        PdfReadOptions? overlayReadOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targetPdfBytes);
        ArgumentNullException.ThrowIfNull(overlayPdfBytes);
        return Task.Run(
            () => PdfOverlayOperations.ApplyPageLayer(targetPdfBytes, overlayPdfBytes, asOverlay: true, options, targetReadOptions, overlayReadOptions),
            cancellationToken);
    }

    /// <summary>Asynchronously stamps <paramref name="underlayPdfBytes"/> beneath <paramref name="targetPdfBytes"/>.</summary>
    public static Task<byte[]> UnderlayAsync(
        byte[] targetPdfBytes,
        byte[] underlayPdfBytes,
        PdfPageLayerOptions? options = null,
        PdfReadOptions? targetReadOptions = null,
        PdfReadOptions? underlayReadOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targetPdfBytes);
        ArgumentNullException.ThrowIfNull(underlayPdfBytes);
        return Task.Run(
            () => PdfOverlayOperations.ApplyPageLayer(targetPdfBytes, underlayPdfBytes, asOverlay: false, options, targetReadOptions, underlayReadOptions),
            cancellationToken);
    }

    /// <summary>Renders a composable <see cref="PdfLayoutContainer"/> onto a page rectangle of an existing PDF.</summary>
    public static byte[] StampContainer(
        byte[] pdfBytes,
        int pageNumber1Based,
        PdfRect rectTopDownPt,
        Action<PdfLayoutContainer> configure,
        PdfReadOptions? readOptions = null) =>
        PdfOverlayOperations.StampContainer(pdfBytes, pageNumber1Based, rectTopDownPt, configure, readOptions);

    /// <summary>Asynchronously stamps a composable <see cref="PdfLayoutContainer"/> onto an existing PDF page.</summary>
    public static Task<byte[]> StampContainerAsync(
        byte[] pdfBytes,
        int pageNumber1Based,
        PdfRect rectTopDownPt,
        Action<PdfLayoutContainer> configure,
        PdfReadOptions? readOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(configure);
        return Task.Run(
            () => PdfOverlayOperations.StampContainer(pdfBytes, pageNumber1Based, rectTopDownPt, configure, readOptions),
            cancellationToken);
    }

    /// <summary>Embeds file attachments into an existing PDF document.</summary>
    public static byte[] AttachFiles(
        byte[] pdfBytes,
        IReadOnlyList<PdfFileAttachment> attachments,
        PdfReadOptions? readOptions = null) =>
        PdfOverlayOperations.AddAttachments(pdfBytes, attachments, readOptions);

    /// <summary>Asynchronously embeds file attachments into a PDF document.</summary>
    public static Task<byte[]> AttachFilesAsync(
        byte[] pdfBytes,
        IReadOnlyList<PdfFileAttachment> attachments,
        PdfReadOptions? readOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(attachments);
        return Task.Run(() => PdfOverlayOperations.AddAttachments(pdfBytes, attachments, readOptions), cancellationToken);
    }

    /// <summary>Reads all embedded file attachments from a PDF document.</summary>
    public static IReadOnlyList<PdfFileAttachment> ReadAttachments(
        byte[] pdfBytes,
        PdfReadOptions? readOptions = null) =>
        PdfOverlayOperations.ReadAttachments(pdfBytes, readOptions);

    /// <summary>Asynchronously extracts all embedded file attachments from a PDF document.</summary>
    public static Task<IReadOnlyList<PdfFileAttachment>> ReadAttachmentsAsync(
        byte[] pdfBytes,
        PdfReadOptions? readOptions = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        return Task.Run(() => PdfOverlayOperations.ReadAttachments(pdfBytes, readOptions), cancellationToken);
    }

    /// <summary>Stamps an image (with optional blending effects, rotation, and flip) onto a 1-based page of an existing PDF.</summary>
    public static byte[] StampImage(
        byte[] pdfBytes,
        byte[] imageBytes,
        int page1Based,
        double xPt,
        double yPt,
        double maxWidthPt,
        double maxHeightPt,
        DocumentImageEffectOptions? effects = null,
        PdfReadOptions? readOptions = null,
        double rotationDegrees = 0.0,
        bool flipHorizontal = false,
        bool flipVertical = false) =>
        PdfDocumentOperations.StampImage(
            pdfBytes, imageBytes, page1Based, xPt, yPt, maxWidthPt, maxHeightPt,
            effects, readOptions, rotationDegrees, flipHorizontal, flipVertical);
}
