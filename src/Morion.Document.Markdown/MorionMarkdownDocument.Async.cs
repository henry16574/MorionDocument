using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Export;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;

namespace Morion.Document.Markdown;

public static partial class MorionMarkdownDocument
{
    /// <summary>非同步讀取 Markdown 檔並匯出為 PDF 檔案。</summary>
    public static async Task SaveMarkdownAsPdfAsync(
        string markdownPath,
        string outputPdfPath,
        MarkdownToPdfOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        string md = await File.ReadAllTextAsync(markdownPath, Utf8NoBom, cancellationToken).ConfigureAwait(false);
        string? baseDir = Path.GetDirectoryName(Path.GetFullPath(markdownPath));
        MarkdownToPdfOptions resolved = options is null
            ? MarkdownToPdfOptions.Default with { BaseDirectory = baseDir }
            : (string.IsNullOrWhiteSpace(options.BaseDirectory) ? options with { BaseDirectory = baseDir } : options);
        byte[] bytes = await Task.Run(() => ConvertMarkdownToPdf(md, resolved), cancellationToken).ConfigureAwait(false);
        EnsureParentDir(outputPdfPath);
        await File.WriteAllBytesAsync(Path.GetFullPath(outputPdfPath), bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>非同步讀取 Markdown 檔並匯出為 Word (<c>.docx</c>) 檔案。</summary>
    public static async Task SaveMarkdownAsWordAsync(
        string markdownPath,
        string outputDocxPath,
        MarkdownToWordOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDocxPath);
        cancellationToken.ThrowIfCancellationRequested();
        string md = await File.ReadAllTextAsync(markdownPath, Utf8NoBom, cancellationToken).ConfigureAwait(false);
        string? baseDir = Path.GetDirectoryName(Path.GetFullPath(markdownPath));
        MarkdownToWordOptions resolved = options is null
            ? MarkdownToWordOptions.Default with { BaseDirectory = baseDir }
            : (string.IsNullOrWhiteSpace(options.BaseDirectory) ? options with { BaseDirectory = baseDir } : options);
        byte[] bytes = await Task.Run(() => ConvertMarkdownToWord(md, resolved), cancellationToken).ConfigureAwait(false);
        EnsureParentDir(outputDocxPath);
        await File.WriteAllBytesAsync(Path.GetFullPath(outputDocxPath), bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>非同步讀取 Markdown 檔並匯出為 PowerPoint (<c>.pptx</c>) 檔案。</summary>
    public static async Task SaveMarkdownAsPresentationAsync(
        string markdownPath,
        string outputPptxPath,
        MarkdownToPresentationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPptxPath);
        cancellationToken.ThrowIfCancellationRequested();
        string md = await File.ReadAllTextAsync(markdownPath, Utf8NoBom, cancellationToken).ConfigureAwait(false);
        string? baseDir = Path.GetDirectoryName(Path.GetFullPath(markdownPath));
        MarkdownToPresentationOptions resolved = options is null
            ? MarkdownToPresentationOptions.Default with { BaseDirectory = baseDir }
            : (string.IsNullOrWhiteSpace(options.BaseDirectory) ? options with { BaseDirectory = baseDir } : options);
        byte[] bytes = await Task.Run(() => ConvertMarkdownToPresentation(md, resolved), cancellationToken).ConfigureAwait(false);
        EnsureParentDir(outputPptxPath);
        await File.WriteAllBytesAsync(Path.GetFullPath(outputPptxPath), bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>非同步讀取 Markdown 檔並匯出為 Excel (<c>.xlsx</c>) 檔案。</summary>
    public static async Task SaveMarkdownAsWorkbookAsync(
        string markdownPath,
        string outputXlsxPath,
        MarkdownToWorkbookOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputXlsxPath);
        cancellationToken.ThrowIfCancellationRequested();
        string md = await File.ReadAllTextAsync(markdownPath, Utf8NoBom, cancellationToken).ConfigureAwait(false);
        byte[] bytes = await Task.Run(() => ConvertMarkdownToWorkbook(md, options), cancellationToken).ConfigureAwait(false);
        EnsureParentDir(outputXlsxPath);
        await File.WriteAllBytesAsync(Path.GetFullPath(outputXlsxPath), bytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>非同步將 Word、Excel、PowerPoint 或 PDF 檔案轉換為 Markdown 與附屬圖片資產。</summary>
    public static async Task<DocumentToMarkdownResult> ConvertToMarkdownAsync(
        string inputPath,
        DocumentToMarkdownOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        cancellationToken.ThrowIfCancellationRequested();
        MarkdownOutlineAndStatsHelper.EnsureNotMacroFile(inputPath);
        byte[] bytes = await File.ReadAllBytesAsync(inputPath, cancellationToken).ConfigureAwait(false);
        return await Task.Run(() => ConvertToMarkdown(bytes, options), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>非同步將 Word、Excel、PowerPoint 或 PDF 檔案轉換並寫入目標 <c>.md</c> 檔。</summary>
    public static async Task<DocumentToMarkdownResult> SaveAsMarkdownAsync(
        string inputPath,
        string outputMarkdownPath,
        DocumentToMarkdownOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputMarkdownPath);
        DocumentToMarkdownResult result = await ConvertToMarkdownAsync(inputPath, options, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Run(() => result.WriteToFile(outputMarkdownPath), cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>非同步將 Markdown 文本轉換為可編譯執行的 <c>Morion.Document</c> C# Fluent API 程式碼。</summary>
    public static Task<DocumentCSharpExportResult> ConvertMarkdownToCSharpAsync(
        string markdown,
        MarkdownCSharpTargetFormat targetFormat = MarkdownCSharpTargetFormat.Word,
        DocumentCSharpExportOptions? csharpOptions = null,
        string? baseDirectory = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.Run(() => ConvertMarkdownToCSharp(markdown, targetFormat, csharpOptions, baseDirectory), cancellationToken);
    }
}
