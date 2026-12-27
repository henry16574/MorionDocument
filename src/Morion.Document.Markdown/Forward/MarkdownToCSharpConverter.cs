using System;
using Morion.Document.Export;
using Morion.Document.Markdown.Contracts;

namespace Morion.Document.Markdown.Forward;

/// <summary>將 Markdown 先轉換為指定目標文件，再反編譯為可獨立編譯的 <c>Morion.Document</c> Fluent C# 程式碼。</summary>
internal static class MarkdownToCSharpConverter
{
    public static DocumentCSharpExportResult Convert(
        string markdown,
        MarkdownCSharpTargetFormat targetFormat = MarkdownCSharpTargetFormat.Word,
        DocumentCSharpExportOptions? csharpOptions = null,
        string? baseDirectory = null)
    {
        if (!Enum.IsDefined(targetFormat))
        {
            throw new ArgumentOutOfRangeException(nameof(targetFormat), targetFormat, "Unsupported target format for C# code generation.");
        }

        string normalizedMarkdown = markdown ?? string.Empty;
        byte[] intermediateBytes = targetFormat switch
        {
            MarkdownCSharpTargetFormat.Pdf => MarkdownToPdfConverter.Convert(normalizedMarkdown, MarkdownToPdfOptions.Default with { BaseDirectory = baseDirectory }),
            MarkdownCSharpTargetFormat.Presentation => MarkdownToPresentationConverter.Convert(normalizedMarkdown, MarkdownToPresentationOptions.Default with { BaseDirectory = baseDirectory }),
            MarkdownCSharpTargetFormat.Workbook => MarkdownToWorkbookConverter.Convert(normalizedMarkdown, MarkdownToWorkbookOptions.Default),
            _ => MarkdownToWordConverter.Convert(normalizedMarkdown, MarkdownToWordOptions.Default with { BaseDirectory = baseDirectory })
        };

        return MorionDocument.ConvertToCSharp(intermediateBytes, csharpOptions);
    }
}
