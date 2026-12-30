using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using Morion.Document.Export;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Forward;
using Morion.Document.Markdown.Reverse;
using Morion.Document.Markdown.Workspace;

namespace Morion.Document.Markdown;

/// <summary>
/// 結合 <c>Morion.Document.Markdown.Core</c> 與 <c>Morion.Document</c> 的純 .NET 10 NativeAOT 雙向文件橋接入口：
/// 支援 Markdown 正向匯出為向量 PDF、Word、PowerPoint、Excel、HTML5 與可編譯 C# Fluent 程式碼，並支援將 OOXML 與 PDF 反向萃取為乾淨 Markdown。
/// </summary>
public static partial class MorionMarkdownDocument
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>將 Markdown 文本轉換為純託管向量 PDF 位元組。</summary>
    public static byte[] ConvertMarkdownToPdf(string markdown, MarkdownToPdfOptions? options = null) =>
        MarkdownToPdfConverter.Convert(markdown, options);

    /// <summary>讀取磁碟 Markdown 檔案並匯出為 PDF 檔案。</summary>
    public static void SaveMarkdownAsPdf(string markdownPath, string outputPdfPath, MarkdownToPdfOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        string? baseDir = Path.GetDirectoryName(Path.GetFullPath(markdownPath));
        MarkdownToPdfOptions resolved = options is null
            ? MarkdownToPdfOptions.Default with { BaseDirectory = baseDir }
            : (string.IsNullOrWhiteSpace(options.BaseDirectory) ? options with { BaseDirectory = baseDir } : options);
        byte[] bytes = ConvertMarkdownToPdf(File.ReadAllText(markdownPath, Utf8NoBom), resolved);
        WriteBytesEnsured(outputPdfPath, bytes);
    }

    /// <summary>將 Markdown 文本轉換為 Word (<c>.docx</c>) 位元組。</summary>
    public static byte[] ConvertMarkdownToWord(string markdown, MarkdownToWordOptions? options = null) =>
        MarkdownToWordConverter.Convert(markdown, options);

    /// <summary>讀取磁碟 Markdown 檔案並匯出為 Word (<c>.docx</c>) 檔案。</summary>
    public static void SaveMarkdownAsWord(string markdownPath, string outputDocxPath, MarkdownToWordOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDocxPath);
        string? baseDir = Path.GetDirectoryName(Path.GetFullPath(markdownPath));
        MarkdownToWordOptions resolved = options is null
            ? MarkdownToWordOptions.Default with { BaseDirectory = baseDir }
            : (string.IsNullOrWhiteSpace(options.BaseDirectory) ? options with { BaseDirectory = baseDir } : options);
        byte[] bytes = ConvertMarkdownToWord(File.ReadAllText(markdownPath, Utf8NoBom), resolved);
        WriteBytesEnsured(outputDocxPath, bytes);
    }

    /// <summary>將 Markdown 文本轉換為 PowerPoint (<c>.pptx</c>) 位元組。</summary>
    public static byte[] ConvertMarkdownToPresentation(string markdown, MarkdownToPresentationOptions? options = null) =>
        MarkdownToPresentationConverter.Convert(markdown, options);

    /// <summary>讀取磁碟 Markdown 檔案並匯出為 PowerPoint (<c>.pptx</c>) 檔案。</summary>
    public static void SaveMarkdownAsPresentation(string markdownPath, string outputPptxPath, MarkdownToPresentationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPptxPath);
        string? baseDir = Path.GetDirectoryName(Path.GetFullPath(markdownPath));
        MarkdownToPresentationOptions resolved = options is null
            ? MarkdownToPresentationOptions.Default with { BaseDirectory = baseDir }
            : (string.IsNullOrWhiteSpace(options.BaseDirectory) ? options with { BaseDirectory = baseDir } : options);
        byte[] bytes = ConvertMarkdownToPresentation(File.ReadAllText(markdownPath, Utf8NoBom), resolved);
        WriteBytesEnsured(outputPptxPath, bytes);
    }

    /// <summary>將 Markdown 文本（GFM 表格與文件大綱）轉換為 Excel (<c>.xlsx</c>) 位元組。</summary>
    public static byte[] ConvertMarkdownToWorkbook(string markdown, MarkdownToWorkbookOptions? options = null) =>
        MarkdownToWorkbookConverter.Convert(markdown, options);

    /// <summary>讀取磁碟 Markdown 檔案並匯出為 Excel (<c>.xlsx</c>) 檔案。</summary>
    public static void SaveMarkdownAsWorkbook(string markdownPath, string outputXlsxPath, MarkdownToWorkbookOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputXlsxPath);
        byte[] bytes = ConvertMarkdownToWorkbook(File.ReadAllText(markdownPath, Utf8NoBom), options);
        WriteBytesEnsured(outputXlsxPath, bytes);
    }

    /// <summary>將 Markdown 文本轉換為 XSS 安全之獨立 Fluent HTML5 字串。</summary>
    public static string ConvertMarkdownToHtml(string markdown, MarkdownToHtmlOptions? options = null) =>
        MarkdownToHtmlConverter.Convert(markdown, options);

    /// <summary>讀取磁碟 Markdown 檔案並匯出為獨立 HTML5 檔案。</summary>
    public static void SaveMarkdownAsHtml(string markdownPath, string outputHtmlPath, MarkdownToHtmlOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(markdownPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputHtmlPath);
        string html = ConvertMarkdownToHtml(File.ReadAllText(markdownPath, Utf8NoBom), options);
        EnsureParentDir(outputHtmlPath);
        File.WriteAllText(Path.GetFullPath(outputHtmlPath), html, Utf8NoBom);
    }

    /// <summary>將 Markdown 轉換為可獨立編譯執行的 <c>Morion.Document</c> C# Fluent API 程式碼。</summary>
    public static DocumentCSharpExportResult ConvertMarkdownToCSharp(
        string markdown,
        MarkdownCSharpTargetFormat targetFormat = MarkdownCSharpTargetFormat.Word,
        DocumentCSharpExportOptions? csharpOptions = null,
        string? baseDirectory = null) =>
        MarkdownToCSharpConverter.Convert(markdown, targetFormat, csharpOptions, baseDirectory);

    /// <summary>將 Word、Excel、PowerPoint 或 PDF 位元組反向萃取為乾淨 Markdown 與附屬圖片資產。</summary>
    public static DocumentToMarkdownResult ConvertToMarkdown(byte[] bytes, DocumentToMarkdownOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new ArgumentException("Document bytes cannot be empty.", nameof(bytes));
        }

        options ??= DocumentToMarkdownOptions.Default;
        if (!options.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        MarkdownSourceDocumentKind kind = DetectSourceKind(bytes);
        return kind switch
        {
            MarkdownSourceDocumentKind.Pdf => PdfToMarkdownConverter.Convert(bytes, options),
            MarkdownSourceDocumentKind.Spreadsheet => WorkbookToMarkdownConverter.Convert(bytes, options),
            MarkdownSourceDocumentKind.Presentation => PresentationToMarkdownConverter.Convert(bytes, options),
            _ => WordToMarkdownConverter.Convert(bytes, options)
        };
    }

    /// <summary>讀取磁碟 Word、Excel、PowerPoint 或 PDF 檔案並反向萃取為 Markdown。</summary>
    public static DocumentToMarkdownResult ConvertToMarkdown(string path, DocumentToMarkdownOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        MarkdownOutlineAndStatsHelper.EnsureNotMacroFile(path);
        return ConvertToMarkdown(File.ReadAllBytes(path), options);
    }

    /// <summary>將磁碟 Word、Excel、PowerPoint 或 PDF 檔案轉換並寫入指定 <c>.md</c> 檔與資產目錄。</summary>
    public static DocumentToMarkdownResult SaveAsMarkdown(
        string inputPath,
        string outputMarkdownPath,
        DocumentToMarkdownOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputMarkdownPath);
        DocumentToMarkdownResult result = ConvertToMarkdown(inputPath, options);
        result.WriteToFile(outputMarkdownPath);
        return result;
    }

    /// <summary>從 Markdown 文本抽取標題大綱導覽節點清單。</summary>
    public static IReadOnlyList<MarkdownOutlineHeading> ExtractOutline(string? markdown) =>
        MarkdownOutlineAndStatsHelper.ExtractOutline(markdown);

    /// <summary>計算 Markdown 文本之字數、字元數、行數、Mermaid 與數學公式等即時統計指標。</summary>
    public static MarkdownDocumentStats ComputeStatistics(string? markdown) =>
        MarkdownOutlineAndStatsHelper.ComputeStatistics(markdown);

    internal static MarkdownSourceDocumentKind DetectSourceKind(byte[] bytes)
    {
        bool startsWithZip = bytes.Length >= 4
            && bytes[0] == (byte)'P'
            && bytes[1] == (byte)'K'
            && bytes[2] == 0x03
            && bytes[3] == 0x04;

        ReadOnlySpan<byte> trimmed = bytes;
        if (trimmed.Length >= 3 && trimmed[0] == 0xEF && trimmed[1] == 0xBB && trimmed[2] == 0xBF)
        {
            trimmed = trimmed[3..];
        }
        while (!trimmed.IsEmpty && trimmed[0] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            trimmed = trimmed[1..];
        }

        if (!startsWithZip && (trimmed.Length < 5 || trimmed[0] != (byte)'<'))
        {
            ReadOnlySpan<byte> headerProbe = bytes.AsSpan(0, Math.Min(bytes.Length, 1024));
            if (headerProbe.IndexOf("%PDF-"u8) >= 0)
            {
                return MarkdownSourceDocumentKind.Pdf;
            }
        }

        if (trimmed.Length >= 5 && trimmed[0] == (byte)'<')
        {
            if (!IsSupportedFlatOpcHeader(trimmed))
            {
                throw new NotSupportedException("XML input is not a supported Flat OPC (<pkg:package>) Office document.");
            }

            int xmlStartOffset = bytes.Length - trimmed.Length;
            return DetectFlatOpcSourceKind(bytes, xmlStartOffset, trimmed.Length);
        }

        try
        {
            using var ms = new MemoryStream(bytes);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
            bool hasWord = false;
            bool hasExcel = false;
            bool hasPpt = false;
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string name = entry.FullName.Replace('\\', '/').TrimStart('/');
                if (name.StartsWith("word/", StringComparison.OrdinalIgnoreCase)) hasWord = true;
                else if (name.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) hasExcel = true;
                else if (name.StartsWith("ppt/", StringComparison.OrdinalIgnoreCase)) hasPpt = true;
            }

            if (hasWord) return MarkdownSourceDocumentKind.Word;
            if (hasPpt) return MarkdownSourceDocumentKind.Presentation;
            if (hasExcel) return MarkdownSourceDocumentKind.Spreadsheet;
        }
        catch (InvalidDataException ex)
        {
            throw new NotSupportedException("Unable to detect supported non-macro OOXML or PDF document kind.", ex);
        }

        throw new NotSupportedException("Unable to detect supported non-macro OOXML or PDF document kind.");
    }

    private static bool IsSupportedFlatOpcHeader(ReadOnlySpan<byte> trimmed)
    {
        if (FlatOpcXmlConverter.IsFlatOpcXml(trimmed))
        {
            return true;
        }

        ReadOnlySpan<byte> header = trimmed[..Math.Min(trimmed.Length, 8192)];
        return header.IndexOf("mso-application"u8) >= 0 &&
               header.IndexOf("http://schemas.microsoft.com/office/2006/xmlPackage"u8) >= 0;
    }

    private static MarkdownSourceDocumentKind DetectFlatOpcSourceKind(byte[] bytes, int offset, int count)
    {
        const string pkgNs = "http://schemas.microsoft.com/office/2006/xmlPackage";
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            MaxCharactersInDocument = OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes
        };

        bool hasWord = false;
        bool hasPpt = false;
        bool hasExcel = false;
        try
        {
            using var ms = new MemoryStream(bytes, offset, count, writable: false);
            using var reader = XmlReader.Create(ms, settings);
            bool alreadyPositioned = false;
            while (alreadyPositioned || reader.Read())
            {
                alreadyPositioned = false;
                if (reader.NodeType == XmlNodeType.Element &&
                    reader.Depth == 1 &&
                    string.Equals(reader.LocalName, "part", StringComparison.Ordinal))
                {
                    string? rawName = reader.GetAttribute("name", pkgNs) ?? reader.GetAttribute("name");
                    if (!string.IsNullOrWhiteSpace(rawName))
                    {
                        string norm = rawName.Replace('\\', '/').TrimStart('/');
                        if (norm.Equals("word/document.xml", StringComparison.OrdinalIgnoreCase)) hasWord = true;
                        else if (norm.Equals("ppt/presentation.xml", StringComparison.OrdinalIgnoreCase) ||
                                 (norm.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) &&
                                  norm.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))) hasPpt = true;
                        else if (norm.Equals("xl/workbook.xml", StringComparison.OrdinalIgnoreCase)) hasExcel = true;
                    }

                    reader.Skip();
                    alreadyPositioned = true;
                }
            }
        }
        catch (XmlException ex)
        {
            throw new NotSupportedException("Unable to parse Flat OPC XML package structure.", ex);
        }

        if (hasWord) return MarkdownSourceDocumentKind.Word;
        if (hasPpt) return MarkdownSourceDocumentKind.Presentation;
        if (hasExcel) return MarkdownSourceDocumentKind.Spreadsheet;
        throw new NotSupportedException("Flat OPC XML package does not contain a supported Word, Excel, or PowerPoint main part.");
    }

    private static void WriteBytesEnsured(string outputPath, byte[] bytes)
    {
        EnsureParentDir(outputPath);
        File.WriteAllBytes(Path.GetFullPath(outputPath), bytes);
    }

    private static void EnsureParentDir(string outputPath)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }
}
