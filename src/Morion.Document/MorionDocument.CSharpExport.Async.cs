using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Export;
using Morion.Document.Templates;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>
    /// Asynchronously converts a Word, Excel, PowerPoint, or PDF file on disk into fluent <c>Morion.Document</c> C# code.
    /// </summary>
    public static async Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        string path,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] rawBytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return await ConvertToCSharpAsync(rawBytes, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Asynchronously converts in-memory document bytes into fluent <c>Morion.Document</c> C# code.
    /// </summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        byte[] bytes,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, opt) => DocumentCSharpExporter.ConvertToCSharp(b, opt), options, cancellationToken);

    /// <summary>
    /// Asynchronously converts a readable document stream into fluent <c>Morion.Document</c> C# code.
    /// </summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        Stream stream,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, opt) => DocumentCSharpExporter.ConvertToCSharp(b, opt), options, cancellationToken);

    /// <summary>
    /// Asynchronously converts a document file on disk to C# code and writes <paramref name="outputCsPath"/>
    /// along with any companion image assets.
    /// </summary>
    public static async Task<DocumentCSharpExportResult> SaveAsCSharpAsync(
        string inputPath,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        cancellationToken.ThrowIfCancellationRequested();

        DocumentCSharpExportResult result = await ConvertToCSharpAsync(inputPath, options, cancellationToken).ConfigureAwait(false);
        await Task.Run(() => result.WriteToFile(outputCsPath), cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Asynchronously converts in-memory document bytes to C# code and writes <paramref name="outputCsPath"/>
    /// along with any companion image assets.
    /// </summary>
    public static async Task<DocumentCSharpExportResult> SaveAsCSharpAsync(
        byte[] bytes,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        cancellationToken.ThrowIfCancellationRequested();

        DocumentCSharpExportResult result = await ConvertToCSharpAsync(bytes, options, cancellationToken).ConfigureAwait(false);
        await Task.Run(() => result.WriteToFile(outputCsPath), cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Asynchronously converts a readable document stream to C# code and writes <paramref name="outputCsPath"/>
    /// along with any companion image assets.
    /// </summary>
    public static async Task<DocumentCSharpExportResult> SaveAsCSharpAsync(
        Stream stream,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        cancellationToken.ThrowIfCancellationRequested();

        DocumentCSharpExportResult result = await ConvertToCSharpAsync(stream, options, cancellationToken).ConfigureAwait(false);
        await Task.Run(() => result.WriteToFile(outputCsPath), cancellationToken).ConfigureAwait(false);
        return result;
    }
}
