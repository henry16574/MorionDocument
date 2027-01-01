using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Export;
using Morion.Document.Media;
using Morion.Document.Merge;
using Morion.Document.Pdf;
using Morion.Document.Spreadsheet;

namespace Morion.Document;

public static partial class MorionDocument
{
    private static readonly Encoding AsyncUtf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Asynchronously validates OPC structure, relationships, macro exclusions, and ECMA-376 XML rules for an OOXML file on disk.</summary>
    public static async Task<OoxmlValidationReport> ValidateAsync(
        string path, OoxmlDocumentKind? expectedKind = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] rawBytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        using var ms = new MemoryStream(rawBytes, writable: false);
        OoxmlValidationReport report = OoxmlPackageValidator.Validate(ms, expectedKind);
        if (OoxmlFormatCatalog.IsMacroEnabledExtension(path) &&
            report.Issues.All(i => i.Code != "OPC_MACRO_NOT_SUPPORTED"))
        {
            var issues = new List<OoxmlValidationIssue>(report.Issues)
            {
                new(OoxmlValidationSeverity.Error, Path.GetFileName(path), "OPC_MACRO_NOT_SUPPORTED",
                    $"Macro-enabled or legacy binary format '{Path.GetExtension(path)}' is strictly prohibited.")
            };
            return new OoxmlValidationReport(report.DetectedKind, issues, report.PartNames);
        }

        return report;
    }

    /// <summary>Asynchronously validates OPC structure and ECMA-376 XML rules for an in-memory OOXML package.</summary>
    public static Task<OoxmlValidationReport> ValidateAsync(
        byte[] bytes, OoxmlDocumentKind? expectedKind = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, kind) =>
        {
            using var ms = new MemoryStream(b, writable: false);
            return OoxmlPackageValidator.Validate(ms, kind);
        }, expectedKind, cancellationToken);

    /// <summary>Asynchronously validates OPC structure and ECMA-376 XML rules for an OOXML stream.</summary>
    public static Task<OoxmlValidationReport> ValidateAsync(
        Stream stream, OoxmlDocumentKind? expectedKind = null, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, kind) =>
        {
            using var ms = new MemoryStream(b, writable: false);
            return OoxmlPackageValidator.Validate(ms, kind);
        }, expectedKind, cancellationToken);

    /// <summary>Asynchronously inspects metadata, part inventory, statistics, and plain text preview of an OOXML file on disk.</summary>
    public static Task<OoxmlInspectionReport> InspectAsync(string path, CancellationToken cancellationToken = default) =>
        ReadOfficeFileAndRunAsync(path, static (b, _) => InspectBytes(b), 0, cancellationToken);

    /// <summary>Asynchronously inspects metadata, part inventory, statistics, and plain text preview of an in-memory OOXML package.</summary>
    public static Task<OoxmlInspectionReport> InspectAsync(byte[] bytes, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, _) => InspectBytes(b), 0, cancellationToken);

    /// <summary>Asynchronously inspects metadata, part inventory, statistics, and plain text preview of an OOXML stream.</summary>
    public static Task<OoxmlInspectionReport> InspectAsync(Stream stream, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, _) => InspectBytes(b), 0, cancellationToken);

    /// <summary>Asynchronously extracts plain text content from an OOXML file on disk.</summary>
    public static async Task<string> ExtractTextAsync(string path, CancellationToken cancellationToken = default) =>
        (await InspectAsync(path, cancellationToken).ConfigureAwait(false)).ExtractedTextPreview;

    /// <summary>Asynchronously extracts plain text content from an in-memory OOXML package.</summary>
    public static async Task<string> ExtractTextAsync(byte[] bytes, CancellationToken cancellationToken = default) =>
        (await InspectAsync(bytes, cancellationToken).ConfigureAwait(false)).ExtractedTextPreview;

    /// <summary>Asynchronously extracts plain text content from an OOXML stream.</summary>
    public static async Task<string> ExtractTextAsync(Stream stream, CancellationToken cancellationToken = default) =>
        (await InspectAsync(stream, cancellationToken).ConfigureAwait(false)).ExtractedTextPreview;

    /// <summary>Asynchronously converts an OOXML file on disk directly to PDF bytes.</summary>
    public static Task<byte[]> ConvertToPdfAsync(
        string path, OoxmlPdfExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadOfficeFileAndRunAsync(path, static (b, opt) => OoxmlPdfExporter.ConvertToPdf(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts an in-memory OOXML package directly to PDF bytes.</summary>
    public static Task<byte[]> ConvertToPdfAsync(
        byte[] bytes, OoxmlPdfExportOptions? options = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, opt) => OoxmlPdfExporter.ConvertToPdf(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts an OOXML stream directly to PDF bytes.</summary>
    public static Task<byte[]> ConvertToPdfAsync(
        Stream stream, OoxmlPdfExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, opt) => OoxmlPdfExporter.ConvertToPdf(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts an OOXML file on disk and writes the generated PDF to <paramref name="outputPdfPath"/>.</summary>
    public static async Task SaveAsPdfAsync(
        string inputPath, string outputPdfPath, OoxmlPdfExportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        byte[] pdfBytes = await ConvertToPdfAsync(inputPath, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPdfPath, pdfBytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously exports an OOXML file on disk to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        string path, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadOfficeFileAndRunAsync(path, static (b, opt) => OoxmlHtmlExporter.ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports an in-memory OOXML package to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        byte[] bytes, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, opt) => OoxmlHtmlExporter.ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports an OOXML stream to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        Stream stream, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, opt) => OoxmlHtmlExporter.ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports an OOXML file on disk and writes the generated HTML5 document to <paramref name="outputHtmlPath"/>.</summary>
    public static async Task SaveAsHtmlAsync(
        string inputPath, string outputHtmlPath, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputHtmlPath);
        string html = await ConvertToHtmlAsync(inputPath, options, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        string fullOutput = EnsureParentDirectory(outputHtmlPath);
        await File.WriteAllTextAsync(fullOutput, html, AsyncUtf8NoBom, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously merges multiple Word documents from disk into a single in-memory <c>.docx</c> package.</summary>
    public static async Task<byte[]> MergeWordAsync(
        IEnumerable<string> paths, WordMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        WordDocumentMerger.Merge(await ReadAllFilesAsync(paths, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple in-memory Word documents into a single <c>.docx</c> package.</summary>
    public static Task<byte[]> MergeWordAsync(
        IEnumerable<byte[]> documents, WordMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        return RunCpuWorkAsync(static s => WordDocumentMerger.Merge(s.documents, s.options), (documents, options), cancellationToken);
    }

    /// <summary>Asynchronously merges multiple Word document streams into a single <c>.docx</c> package.</summary>
    public static async Task<byte[]> MergeWordAsync(
        IEnumerable<Stream> streams, WordMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        WordDocumentMerger.Merge(await ReadAllStreamsAsync(streams, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple Word documents on disk and writes the combined document to <paramref name="outputPath"/>.</summary>
    public static async Task MergeWordToFileAsync(
        IEnumerable<string> inputPaths, string outputPath, WordMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);
        byte[] merged = await MergeWordAsync(inputPaths, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPath, merged, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously merges multiple PowerPoint presentations from disk into a single in-memory <c>.pptx</c> package.</summary>
    public static async Task<byte[]> MergePresentationsAsync(
        IEnumerable<string> paths, PresentationMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        PresentationMerger.Merge(await ReadAllFilesAsync(paths, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple in-memory PowerPoint presentations into a single <c>.pptx</c> package.</summary>
    public static Task<byte[]> MergePresentationsAsync(
        IEnumerable<byte[]> presentations, PresentationMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presentations);
        return RunCpuWorkAsync(static s => PresentationMerger.Merge(s.presentations, s.options), (presentations, options), cancellationToken);
    }

    /// <summary>Asynchronously merges multiple PowerPoint presentation streams into a single <c>.pptx</c> package.</summary>
    public static async Task<byte[]> MergePresentationsAsync(
        IEnumerable<Stream> streams, PresentationMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        PresentationMerger.Merge(await ReadAllStreamsAsync(streams, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple PowerPoint presentations on disk and writes the combined deck to <paramref name="outputPath"/>.</summary>
    public static async Task MergePresentationsToFileAsync(
        IEnumerable<string> inputPaths, string outputPath, PresentationMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);
        byte[] merged = await MergePresentationsAsync(inputPaths, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPath, merged, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously merges multiple Excel workbooks from disk into a single in-memory <c>.xlsx</c> package.</summary>
    public static async Task<byte[]> MergeWorkbooksAsync(
        IEnumerable<string> paths, WorkbookMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        WorkbookMerger.Merge(await ReadAllFilesAsync(paths, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple in-memory Excel workbooks into a single <c>.xlsx</c> package.</summary>
    public static Task<byte[]> MergeWorkbooksAsync(
        IEnumerable<byte[]> workbooks, WorkbookMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workbooks);
        return RunCpuWorkAsync(static s => WorkbookMerger.Merge(s.workbooks, s.options), (workbooks, options), cancellationToken);
    }

    /// <summary>Asynchronously merges multiple Excel workbook streams into a single <c>.xlsx</c> package.</summary>
    public static async Task<byte[]> MergeWorkbooksAsync(
        IEnumerable<Stream> streams, WorkbookMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        WorkbookMerger.Merge(await ReadAllStreamsAsync(streams, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple Excel workbooks on disk and writes the combined workbook to <paramref name="outputPath"/>.</summary>
    public static async Task MergeWorkbooksToFileAsync(
        IEnumerable<string> inputPaths, string outputPath, WorkbookMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);
        byte[] merged = await MergeWorkbooksAsync(inputPaths, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPath, merged, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously compresses embedded raster media inside an in-memory OOXML package.</summary>
    public static Task<(byte[] Bytes, OoxmlImageCompressionReport Report)> CompressImagesAsync(
        byte[] packageBytes, OoxmlImageCompressionOptions? options = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(packageBytes, static (b, opt) => OoxmlImageCompressor.Compress(b, opt), options, cancellationToken);

    /// <summary>Asynchronously compresses embedded raster media inside <paramref name="inputPath"/> and saves the result to <paramref name="outputPath"/>.</summary>
    public static async Task<OoxmlImageCompressionReport> CompressImagesAsync(
        string inputPath, string outputPath, OoxmlImageCompressionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] inputBytes = await File.ReadAllBytesAsync(inputPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        (byte[] outputBytes, OoxmlImageCompressionReport report) = OoxmlImageCompressor.Compress(inputBytes, options);
        await WriteFileBytesAsync(outputPath, outputBytes, cancellationToken).ConfigureAwait(false);
        return report;
    }

    /// <summary>Asynchronously fills AcroForm fields in a PDF file on disk and returns the resulting PDF bytes.</summary>
    public static async Task<byte[]> FillPdfFormAsync(
        string path, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(fieldValues);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] pdfBytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return PdfAcroFormFiller.Fill(pdfBytes, fieldValues, options);
    }

    /// <summary>Asynchronously fills AcroForm fields in an in-memory PDF document and returns the resulting PDF bytes.</summary>
    public static Task<byte[]> FillPdfFormAsync(
        byte[] bytes, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(fieldValues);
        return RunCpuWorkAsync(static s => PdfAcroFormFiller.Fill(s.bytes, s.fieldValues, s.options), (bytes, fieldValues, options), cancellationToken);
    }

    /// <summary>Asynchronously fills AcroForm fields in a PDF stream and returns the resulting PDF bytes.</summary>
    public static async Task<byte[]> FillPdfFormAsync(
        Stream stream, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(fieldValues);
        byte[] pdfBytes = await ReadStreamBytesAsync(stream, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return PdfAcroFormFiller.Fill(pdfBytes, fieldValues, options);
    }

    /// <summary>Asynchronously fills AcroForm fields in <paramref name="inputPath"/> and writes the resulting PDF to <paramref name="outputPath"/>.</summary>
    public static async Task FillPdfFormToFileAsync(
        string inputPath, string outputPath, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(fieldValues);
        byte[] filledBytes = await FillPdfFormAsync(inputPath, fieldValues, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPath, filledBytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously applies normalized-coordinate text override patches onto an in-memory PDF 1.4–2.0 document.</summary>
    public static Task<byte[]> ApplyPdfTextPatchesAsync(
        byte[] pdfBytes,
        IReadOnlyList<PdfTextPatch> patches,
        PdfTextPatchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(patches);
        return RunCpuWorkAsync(static s => PdfTextPatcher.Apply(s.pdfBytes, s.patches, s.options), (pdfBytes, patches, options), cancellationToken);
    }

    /// <summary>Asynchronously applies normalized-coordinate text override patches from <paramref name="inputPath"/> and writes the patched PDF to <paramref name="outputPath"/>.</summary>
    public static async Task ApplyPdfTextPatchesAsync(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfTextPatch> patches,
        PdfTextPatchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(patches);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] pdfBytes = await File.ReadAllBytesAsync(inputPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] patched = PdfTextPatcher.Apply(pdfBytes, patches, options);
        await WriteFileBytesAsync(outputPath, patched, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously reads an A1 notation range slice from an Excel workbook file on disk.</summary>
    public static Task<SpreadsheetRangeReadData> ReadWorkbookRangeAsync(
        string path, string a1Range, string? defaultSheetName = null, CancellationToken cancellationToken = default) =>
        ReadOfficeFileAndRunAsync(
            path,
            static (b, state) => ReadWorkbook(b).ReadRange(state.Range, state.Sheet),
            (Range: a1Range, Sheet: defaultSheetName),
            cancellationToken);

    /// <summary>Asynchronously reads an A1 notation range slice from an in-memory Excel workbook byte array.</summary>
    public static Task<SpreadsheetRangeReadData> ReadWorkbookRangeAsync(
        byte[] bytes, string a1Range, string? defaultSheetName = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(
            bytes,
            static (b, state) => ReadWorkbook(b).ReadRange(state.Range, state.Sheet),
            (Range: a1Range, Sheet: defaultSheetName),
            cancellationToken);

    /// <summary>Asynchronously reads an A1 notation range slice from an Excel workbook stream.</summary>
    public static Task<SpreadsheetRangeReadData> ReadWorkbookRangeAsync(
        Stream stream, string a1Range, string? defaultSheetName = null, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(
            stream,
            static (b, state) => ReadWorkbook(b).ReadRange(state.Range, state.Sheet),
            (Range: a1Range, Sheet: defaultSheetName),
            cancellationToken);

    private static OoxmlInspectionReport InspectBytes(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        return OoxmlPackageInspector.Inspect(ms);
    }

    private static Task<TResult> RunBufferedAsync<TState, TResult>(
        byte[] bytes, Func<byte[], TState, TResult> work, TState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TResult>(cancellationToken);
        }

        return !Thread.CurrentThread.IsThreadPoolThread && SynchronizationContext.Current is not null
            ? OffloadCpuWorkAsync(static s => s.work(s.bytes, s.state), (bytes, work, state), cancellationToken)
            : Task.FromResult(work(bytes, state));
    }

    internal static Task<TResult> RunCpuWorkAsync<TState, TResult>(
        Func<TState, TResult> work, TState state, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TResult>(cancellationToken);
        }

        return !Thread.CurrentThread.IsThreadPoolThread && SynchronizationContext.Current is not null
            ? OffloadCpuWorkAsync(work, state, cancellationToken)
            : Task.FromResult(work(state));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static Task<TResult> OffloadCpuWorkAsync<TState, TResult>(
        Func<TState, TResult> work, TState state, CancellationToken cancellationToken) =>
        Task.Run(() => work(state), cancellationToken);

    private static async Task<TResult> ReadOfficeFileAndRunAsync<TState, TResult>(
        string path, Func<byte[], TState, TResult> work, TState state, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return work(bytes, state);
    }

    private static async Task<TResult> ReadStreamAndRunAsync<TState, TResult>(
        Stream stream, Func<byte[], TState, TResult> work, TState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = await ReadStreamBytesAsync(stream, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return work(bytes, state);
    }

    private static async Task<byte[]> ReadStreamBytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        long maxBytes = OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes;
        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> seg) && ms.Position == 0)
        {
            if (seg.Count > maxBytes)
            {
                throw new InvalidDataException($"Input stream exceeds maximum allowed size ({maxBytes} bytes).");
            }

            return seg.ToArray();
        }

        if (stream.CanSeek)
        {
            long remaining = stream.Length - stream.Position;
            if (remaining > maxBytes)
            {
                throw new InvalidDataException($"Input stream exceeds maximum allowed size ({maxBytes} bytes).");
            }
        }

        using var copy = new MemoryStream();
        byte[] buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long totalRead = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                totalRead += read;
                if (totalRead > maxBytes)
                {
                    throw new InvalidDataException($"Input stream exceeds maximum allowed size ({maxBytes} bytes).");
                }

                copy.Write(buffer, 0, read);
            }
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }

        return copy.ToArray();
    }

    private static async Task<List<byte[]>> ReadAllFilesAsync(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var result = new List<byte[]>();
        foreach (string path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
            result.Add(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private static async Task<List<byte[]>> ReadAllStreamsAsync(IEnumerable<Stream> streams, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(streams);
        var result = new List<byte[]>();
        foreach (Stream stream in streams)
        {
            ArgumentNullException.ThrowIfNull(stream);
            result.Add(await ReadStreamBytesAsync(stream, cancellationToken).ConfigureAwait(false));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }

    private static string EnsureParentDirectory(string outputPath)
    {
        string fullOutput = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        return fullOutput;
    }

    private static async Task WriteFileBytesAsync(string outputPath, byte[] bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string fullOutput = EnsureParentDirectory(outputPath);
        await File.WriteAllBytesAsync(fullOutput, bytes, cancellationToken).ConfigureAwait(false);
    }
}
