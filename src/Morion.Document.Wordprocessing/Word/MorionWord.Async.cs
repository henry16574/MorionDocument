using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Export;
using Morion.Document.Merge;

namespace Morion.Document.Word;

public static partial class MorionWord
{
    /// <summary>Asynchronously merges multiple Word documents from disk into a single in-memory <c>.docx</c> package.</summary>
    public static async Task<byte[]> MergeAsync(
        IEnumerable<string> paths, WordMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        WordDocumentMerger.Merge(await ReadAllFilesAsync(paths, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple in-memory Word documents into a single <c>.docx</c> package.</summary>
    public static Task<byte[]> MergeAsync(
        IEnumerable<byte[]> documents, WordMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documents);
        return RunCpuWorkAsync(static s => WordDocumentMerger.Merge(s.documents, s.options), (documents, options), cancellationToken);
    }

    /// <summary>Asynchronously merges multiple Word document streams into a single <c>.docx</c> package.</summary>
    public static async Task<byte[]> MergeAsync(
        IEnumerable<Stream> streams, WordMergeOptions? options = null, CancellationToken cancellationToken = default) =>
        WordDocumentMerger.Merge(await ReadAllStreamsAsync(streams, cancellationToken).ConfigureAwait(false), options);

    /// <summary>Asynchronously merges multiple Word documents on disk and writes the combined document to <paramref name="outputPath"/>.</summary>
    public static async Task MergeToFileAsync(
        IEnumerable<string> inputPaths, string outputPath, WordMergeOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);
        byte[] merged = await MergeAsync(inputPaths, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPath, merged, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously reads all native OOXML WordprocessingML tracked revisions from an in-memory Word document.</summary>
    public static Task<IReadOnlyList<WordTrackedRevision>> ReadRevisionsAsync(
        byte[] docxBytes,
        CancellationToken cancellationToken = default) =>
        RunBufferedAsync(docxBytes, static (b, _) => WordTrackChangesService.ReadRevisions(b), 0, cancellationToken);

    /// <summary>Asynchronously records a tracked paragraph edit emitting valid OOXML <c>&lt;w:del&gt;</c> and <c>&lt;w:ins&gt;</c> elements.</summary>
    public static Task<byte[]> RecordTrackedParagraphChangeAsync(
        byte[] docxBytes,
        int paragraphIndex,
        string newText,
        string author,
        DateTimeOffset timestampUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        ArgumentNullException.ThrowIfNull(newText);
        ArgumentException.ThrowIfNullOrWhiteSpace(author);
        return RunCpuWorkAsync(
            static s => WordTrackChangesService.RecordTrackedParagraphChange(s.docxBytes, s.paragraphIndex, s.newText, s.author, s.timestampUtc),
            (docxBytes, paragraphIndex, newText, author, timestampUtc),
            cancellationToken);
    }

    /// <summary>Asynchronously applies granular accept/reject decisions to tracked Word revisions.</summary>
    public static Task<byte[]> ApplyRevisionDecisionsAsync(
        byte[] docxBytes,
        IReadOnlyList<WordRevisionDecision> decisions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        ArgumentNullException.ThrowIfNull(decisions);
        return RunCpuWorkAsync(static s => WordTrackChangesService.ApplyDecisions(s.docxBytes, s.decisions), (docxBytes, decisions), cancellationToken);
    }

    /// <summary>Asynchronously accepts all tracked revisions in a Word document.</summary>
    public static Task<byte[]> AcceptAllRevisionsAsync(
        byte[] docxBytes,
        CancellationToken cancellationToken = default) =>
        RunBufferedAsync(docxBytes, static (b, _) => WordTrackChangesService.AcceptAll(b), 0, cancellationToken);

    /// <summary>Asynchronously rejects all tracked revisions in a Word document.</summary>
    public static Task<byte[]> RejectAllRevisionsAsync(
        byte[] docxBytes,
        CancellationToken cancellationToken = default) =>
        RunBufferedAsync(docxBytes, static (b, _) => WordTrackChangesService.RejectAll(b), 0, cancellationToken);

    /// <summary>Asynchronously exports a Word file on disk to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        string path, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadOfficeFileAndRunAsync(path, static (b, opt) => ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports an in-memory Word document to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        byte[] bytes, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, opt) => ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports a Word document stream to a responsive HTML5 string.</summary>
    public static Task<string> ConvertToHtmlAsync(
        Stream stream, OoxmlHtmlExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, opt) => ConvertToHtml(b, opt), options, cancellationToken);

    /// <summary>Asynchronously exports a Word file on disk and writes the generated HTML5 file to <paramref name="outputHtmlPath"/>.</summary>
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

    /// <summary>Asynchronously converts a Word file on disk into fluent C# source code.</summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        string path, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadOfficeFileAndRunAsync(path, static (b, opt) => ConvertToCSharp(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts in-memory Word bytes into fluent C# source code.</summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        byte[] bytes, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default) =>
        RunBufferedAsync(bytes, static (b, opt) => ConvertToCSharp(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts a Word stream into fluent C# source code.</summary>
    public static Task<DocumentCSharpExportResult> ConvertToCSharpAsync(
        Stream stream, DocumentCSharpExportOptions? options = null, CancellationToken cancellationToken = default) =>
        ReadStreamAndRunAsync(stream, static (b, opt) => ConvertToCSharp(b, opt), options, cancellationToken);

    /// <summary>Asynchronously converts a Word file on disk into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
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

    /// <summary>Asynchronously converts in-memory Word bytes into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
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

    /// <summary>Asynchronously converts a Word stream into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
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
        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> seg) && ms.Position == 0)
        {
            return seg.ToArray();
        }

        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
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

    private static async Task WriteFileBytesAsync(string outputPath, byte[] bytes, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string fullOutput = EnsureParentDirectory(outputPath);
        await File.WriteAllBytesAsync(fullOutput, bytes, cancellationToken).ConfigureAwait(false);
    }
}
