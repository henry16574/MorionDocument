using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Export;
using Morion.Document.Merge;

namespace Morion.Document.Presentation;

public static partial class MorionPresentation
{
    /// <summary>Asynchronously merges multiple PowerPoint presentations from disk into a single in-memory <c>.pptx</c> package.</summary>
    public static async Task<byte[]> MergeAsync(
        IEnumerable<string> paths, PresentationMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        PresentationMerger.Merge(await ReadAllFilesAsync(paths, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple in-memory PowerPoint presentations into a single <c>.pptx</c> package.</summary>
    public static Task<byte[]> MergeAsync(
        IEnumerable<byte[]> presentations, PresentationMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presentations);
        return RunCpuWorkAsync(static s => PresentationMerger.Merge(s.presentations, s.options), (presentations, options), cancellationToken);
    }

    /// <summary>Asynchronously merges multiple PowerPoint presentation streams into a single <c>.pptx</c> package.</summary>
    public static async Task<byte[]> MergeAsync(
        IEnumerable<Stream> streams, PresentationMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        PresentationMerger.Merge(await ReadAllStreamsAsync(streams, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple PowerPoint presentations on disk and writes the combined deck to <paramref name="outputPath"/>.</summary>
    public static async Task MergeToFileAsync(
        IEnumerable<string> inputPaths, string outputPath, PresentationMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);
        byte[] merged = await MergeAsync(inputPaths, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPath, merged, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously exports a PowerPoint file on disk to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        string path, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadOfficeFileAndRunAsync(path, static (b, opt) => ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports an in-memory PowerPoint presentation to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        byte[] bytes, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, opt) => ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports a PowerPoint stream to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        Stream stream, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, opt) => ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports a PowerPoint file on disk and writes the generated HTML5 file to <paramref name="outputHtmlPath"/>.</summary>
    public static async Task SaveAsHtmlAsync(
        string inputPath, string outputHtmlPath, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputHtmlPath);
        string html = await ConvertToHtmlAsync(inputPath, options, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        string fullOutput = EnsureParentDirectory(outputHtmlPath);
        await File.WriteAllTextAsync(fullOutput, html, Utf8NoBom, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously converts a PowerPoint file on disk into fluent C# source code.</summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        string path, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadOfficeFileAndRunAsync(path, static (b, opt) => ConvertToCSharp(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts in-memory PowerPoint bytes into fluent C# source code.</summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        byte[] bytes, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, opt) => ConvertToCSharp(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts a PowerPoint stream into fluent C# source code.</summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        Stream stream, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, opt) => ConvertToCSharp(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts a PowerPoint file on disk into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static async Task<DocumentCSharpExportResult> SaveAsCSharpAsync(
        string inputPath, string outputCsPath, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = await ConvertToCSharpAsync(inputPath, options, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Asynchronously converts in-memory PowerPoint bytes into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static async Task<DocumentCSharpExportResult> SaveAsCSharpAsync(
        byte[] bytes, string outputCsPath, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = await ConvertToCSharpAsync(bytes, options, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Asynchronously converts a PowerPoint stream into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static async Task<DocumentCSharpExportResult> SaveAsCSharpAsync(
        Stream stream, string outputCsPath, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = await ConvertToCSharpAsync(stream, options, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        result.WriteToFile(outputCsPath);
        return result;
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

    private static Task<TResult> RunCpuWorkAsync<TState, TResult>(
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
        const long maxBytes = OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes;

        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> seg) && ms.Position == 0)
        {
            if (seg.Count > maxBytes)
            {
                throw new InvalidDataException(
                    $"Input stream exceeds maximum allowed size ({maxBytes} bytes).");
            }

            return seg.ToArray();
        }

        if (stream.CanSeek)
        {
            long remaining = stream.Length - stream.Position;
            if (remaining > maxBytes)
            {
                throw new InvalidDataException(
                    $"Input stream exceeds maximum allowed size ({maxBytes} bytes).");
            }
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            using var copy = new MemoryStream();
            long totalRead = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
            {
                totalRead += read;
                if (totalRead > maxBytes)
                {
                    throw new InvalidDataException(
                        $"Input stream exceeds maximum allowed size ({maxBytes} bytes).");
                }

                copy.Write(buffer, 0, read);
            }

            return copy.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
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

    private static async Task WriteFileBytesAsync(string outputPath, byte[] bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string fullOutput = EnsureParentDirectory(outputPath);
        await File.WriteAllBytesAsync(fullOutput, bytes, cancellationToken).ConfigureAwait(false);
    }
}
