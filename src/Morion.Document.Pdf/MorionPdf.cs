using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Export;
using Morion.Document.Pdf.Html;

namespace Morion.Document.Pdf;

/// <summary>
/// Standalone public static façade for the pure-managed <c>Morion.Document.Pdf</c> engine (zero OOXML dependencies).
/// </summary>
public static partial class MorionPdf
{
    /// <summary>Creates a new fluent PDF 1.7 / 2.0 document builder.</summary>
    public static PdfDocumentBuilder Create() => new();

    /// <summary>Opens a PDF 1.4–2.0 document from disk for object inspection, text extraction, and form reading.</summary>
    public static PdfReaderDocument Open(string path, PdfReadOptions? options = null) =>
        PdfReaderDocument.Open(path, options);

    /// <summary>Opens a PDF 1.4–2.0 document from in-memory bytes.</summary>
    public static PdfReaderDocument Open(byte[] bytes, PdfReadOptions? options = null) =>
        PdfReaderDocument.Open(bytes, options);

    /// <summary>Opens a PDF 1.4–2.0 document from a readable stream.</summary>
    public static PdfReaderDocument Open(Stream stream, PdfReadOptions? options = null) =>
        PdfReaderDocument.Open(stream, options);

    /// <summary>Inspects structural metadata, encryption state, and page statistics of a PDF file on disk.</summary>
    public static PdfInspectionReport Inspect(string path) =>
        PdfPackageInspector.Inspect(path);

    /// <summary>Inspects structural metadata, encryption state, and page statistics of an in-memory PDF document.</summary>
    public static PdfInspectionReport Inspect(byte[] bytes) =>
        PdfPackageInspector.Inspect(bytes);

    /// <summary>Inspects structural metadata, encryption state, and page statistics of a PDF stream.</summary>
    public static PdfInspectionReport Inspect(Stream stream) =>
        PdfPackageInspector.Inspect(stream);

    /// <summary>Extracts all readable text from a PDF file on disk.</summary>
    public static string ExtractText(string path, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(path, options);
        return doc.ExtractAllText();
    }

    /// <summary>Extracts all readable text from an in-memory PDF document.</summary>
    public static string ExtractText(byte[] bytes, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(bytes, options);
        return doc.ExtractAllText();
    }

    /// <summary>Extracts all readable text from a PDF stream.</summary>
    public static string ExtractText(Stream stream, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(stream, options);
        return doc.ExtractAllText();
    }

    /// <summary>Asynchronously extracts all readable text from a PDF file on disk.</summary>
    public static async Task<string> ExtractTextAsync(
        string path,
        PdfReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return ExtractText(bytes, options);
    }

    /// <summary>Asynchronously extracts all readable text from an in-memory PDF document.</summary>
    public static Task<string> ExtractTextAsync(
        byte[] bytes,
        PdfReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return RunCpuWorkAsync(static s => ExtractText(s.bytes, s.options), (bytes, options), cancellationToken);
    }

    /// <summary>Asynchronously extracts all readable text from a PDF stream.</summary>
    public static async Task<string> ExtractTextAsync(
        Stream stream,
        PdfReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = await ReadStreamBytesAsync(stream, cancellationToken).ConfigureAwait(false);
        return ExtractText(bytes, options);
    }

    /// <summary>Converts an HTML5 + CSS3 markup string directly into an in-memory PDF document.</summary>
    public static byte[] ConvertHtmlToPdf(string html, HtmlToPdfOptions? options = null) =>
        HtmlToPdfLayoutCompiler.CompileToPdfBytes(html, options);

    /// <summary>Reads an HTML5 + CSS3 UTF-8 stream and converts it into an in-memory PDF document.</summary>
    public static byte[] ConvertHtmlToPdf(Stream htmlStream, HtmlToPdfOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(htmlStream);
        using var reader = new StreamReader(htmlStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return HtmlToPdfLayoutCompiler.CompileToPdfBytes(reader.ReadToEnd(), options);
    }

    /// <summary>Reads an HTML5 file from disk (auto-setting <see cref="HtmlToPdfOptions.BaseDirectory"/> when unset) and converts it to PDF bytes.</summary>
    public static byte[] ConvertHtmlFileToPdf(string htmlPath, HtmlToPdfOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlPath);
        string fullPath = Path.GetFullPath(htmlPath);
        HtmlToPdfOptions effective = CloneWithBaseDirectory(options, Path.GetDirectoryName(fullPath));
        return HtmlToPdfLayoutCompiler.CompileToPdfBytes(File.ReadAllText(fullPath, Encoding.UTF8), effective);
    }

    /// <summary>Converts an HTML5 + CSS3 markup string and saves the generated PDF to <paramref name="outputPdfPath"/>.</summary>
    public static void SaveHtmlAsPdf(string html, string outputPdfPath, HtmlToPdfOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, HtmlToPdfLayoutCompiler.CompileToPdfBytes(html, options));
    }

    /// <summary>Reads an HTML5 file from <paramref name="inputHtmlPath"/> and saves the generated PDF to <paramref name="outputPdfPath"/>.</summary>
    public static void SaveHtmlFileAsPdf(string inputHtmlPath, string outputPdfPath, HtmlToPdfOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputHtmlPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, ConvertHtmlFileToPdf(inputHtmlPath, options));
    }

    /// <summary>Asynchronously converts an HTML5 + CSS3 markup string into an in-memory PDF document.</summary>
    public static Task<byte[]> ConvertHtmlToPdfAsync(
        string html,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        return RunCpuWorkAsync(static s => HtmlToPdfLayoutCompiler.CompileToPdfBytes(s.html, s.options), (html, options), cancellationToken);
    }

    /// <summary>Asynchronously converts an HTML5 + CSS3 UTF-8 stream into an in-memory PDF document.</summary>
    public static async Task<byte[]> ConvertHtmlToPdfAsync(
        Stream htmlStream,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(htmlStream);
        cancellationToken.ThrowIfCancellationRequested();
        using var reader = new StreamReader(htmlStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        string html = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return HtmlToPdfLayoutCompiler.CompileToPdfBytes(html, options);
    }

    /// <summary>Asynchronously reads an HTML5 file from disk and converts it into an in-memory PDF document.</summary>
    public static async Task<byte[]> ConvertHtmlFileToPdfAsync(
        string htmlPath,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(htmlPath);
        cancellationToken.ThrowIfCancellationRequested();
        string fullPath = Path.GetFullPath(htmlPath);
        string html = await File.ReadAllTextAsync(fullPath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        HtmlToPdfOptions effective = CloneWithBaseDirectory(options, Path.GetDirectoryName(fullPath));
        return HtmlToPdfLayoutCompiler.CompileToPdfBytes(html, effective);
    }

    /// <summary>Asynchronously converts an HTML5 + CSS3 string and writes the generated PDF to <paramref name="outputPdfPath"/>.</summary>
    public static async Task SaveHtmlAsPdfAsync(
        string html,
        string outputPdfPath,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] pdf = HtmlToPdfLayoutCompiler.CompileToPdfBytes(html, options);
        await WriteFileBytesAsync(outputPdfPath, pdf, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously reads an HTML5 file from <paramref name="inputHtmlPath"/> and saves the generated PDF to <paramref name="outputPdfPath"/>.</summary>
    public static async Task SaveHtmlFileAsPdfAsync(
        string inputHtmlPath,
        string outputPdfPath,
        HtmlToPdfOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputHtmlPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        byte[] pdf = await ConvertHtmlFileToPdfAsync(inputHtmlPath, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPdfPath, pdf, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Converts a PDF file on disk into compilable fluent C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(string path, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return ConvertToCSharp(File.ReadAllBytes(path), options);
    }

    /// <summary>Converts in-memory PDF bytes into compilable fluent C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(byte[] bytes, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
            throw new InvalidDataException("Source PDF payload cannot be empty.");
        DocumentCSharpExportOptions effective = ValidateCSharpOptions(options);
        return PdfCSharpConverter.Convert(bytes, effective);
    }

    /// <summary>Converts a readable PDF stream into compilable fluent C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(Stream stream, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return ConvertToCSharp(ReadStreamBytes(stream), options);
    }

    /// <summary>Converts a PDF file on disk to C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(string inputPath, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(inputPath, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Converts in-memory PDF bytes to C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(byte[] bytes, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(bytes, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Converts a readable PDF stream to C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(Stream stream, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(stream, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Asynchronously converts a PDF file on disk into compilable fluent C# source code.</summary>
    public static async Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        string path,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return ConvertToCSharp(bytes, options);
    }

    /// <summary>Asynchronously converts in-memory PDF bytes into compilable fluent C# source code.</summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        byte[] bytes,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return RunCpuWorkAsync(static s => ConvertToCSharp(s.bytes, s.options), (bytes, options), cancellationToken);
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

    /// <summary>Asynchronously converts a readable PDF stream into compilable fluent C# source code.</summary>
    public static async Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        Stream stream,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = await ReadStreamBytesAsync(stream, cancellationToken).ConfigureAwait(false);
        return ConvertToCSharp(bytes, options);
    }

    /// <summary>Asynchronously converts a PDF file on disk to C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static async Task<DocumentCSharpExportResult> SaveAsCSharpAsync(
        string inputPath,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = await ConvertToCSharpAsync(inputPath, options, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        result.WriteToFile(outputCsPath);
        return result;
    }

    private static DocumentCSharpExportOptions ValidateCSharpOptions(DocumentCSharpExportOptions? options)
    {
        DocumentCSharpExportOptions effective = options ?? new DocumentCSharpExportOptions();
        if (!effective.IsValidSemanticContract(out string? violation))
            throw new ArgumentException(violation, nameof(options));
        return effective;
    }

    private static HtmlToPdfOptions CloneWithBaseDirectory(HtmlToPdfOptions? source, string? fallbackDir)
    {
        if (source is null)
            return new HtmlToPdfOptions { BaseDirectory = fallbackDir };
        if (!string.IsNullOrWhiteSpace(source.BaseDirectory))
            return source;

        var copy = new HtmlToPdfOptions
        {
            PageSize = source.PageSize,
            Margins = source.Margins,
            Title = source.Title,
            Author = source.Author,
            Subject = source.Subject,
            HeaderHtml = source.HeaderHtml,
            FooterHtml = source.FooterHtml,
            BaseCss = source.BaseCss,
            BaseDirectory = fallbackDir,
            AllowLocalFileImages = source.AllowLocalFileImages,
            AutoBookmarksFromHeadings = source.AutoBookmarksFromHeadings,
            PdfVersion = source.PdfVersion,
            PdfAConformance = source.PdfAConformance,
            PdfUaConformance = source.PdfUaConformance,
            LanguageTag = source.LanguageTag,
            Linearization = source.Linearization,
            DefaultFontFamily = source.DefaultFontFamily,
            DefaultFontSizePt = source.DefaultFontSizePt,
            DefaultEmbeddedFontBytes = source.DefaultEmbeddedFontBytes
        };
        foreach (var f in source.RegisteredFonts)
            copy.RegisteredFonts.Add(f);
        return copy;
    }

    private static void WriteBytesEnsuringDirectory(string outputPath, byte[] bytes)
    {
        string full = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(full, bytes);
    }

    private static async Task WriteFileBytesAsync(string outputPath, byte[] bytes, CancellationToken cancellationToken)
    {
        string full = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(full, bytes, cancellationToken).ConfigureAwait(false);
    }

    private static byte[] ReadStreamBytes(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static async Task<byte[]> ReadStreamBytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms, cancellationToken).ConfigureAwait(false);
        return ms.ToArray();
    }
}
