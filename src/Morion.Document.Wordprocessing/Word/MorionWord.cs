using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Morion.Document.Export;
using Morion.Document.Merge;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Word;

/// <summary>
/// Standalone fluent entry point for creating, editing, reading, merging, tracking revisions,
/// applying themes, and exporting WordprocessingML (<c>.docx</c>, <c>.dotx</c>, Flat OPC <c>.xml</c>)
/// documents without referencing the umbrella <c>Morion.Document</c> package.
/// </summary>
public static partial class MorionWord
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Creates a new fluent Word (<c>.docx</c> / <c>.dotx</c>) document builder.</summary>
    public static WordDocumentBuilder Create() => new();

    /// <summary>Opens a Word document or template (<c>.docx</c>, <c>.dotx</c>, Flat OPC <c>.xml</c>) from disk for editing.</summary>
    public static WordTemplateEditor OpenTemplate(string path) => WordTemplateEditor.Open(path);

    /// <summary>Opens a Word document or template from in-memory bytes for editing.</summary>
    public static WordTemplateEditor OpenTemplate(byte[] bytes) => WordTemplateEditor.Open(bytes);

    /// <summary>Opens a Word document or template from a stream for editing.</summary>
    public static WordTemplateEditor OpenTemplate(Stream stream) => WordTemplateEditor.Open(stream);

    /// <summary>Opens an existing Word document from disk for fluent editing (alias of <see cref="OpenTemplate(string)"/>).</summary>
    public static WordTemplateEditor Edit(string path) => WordTemplateEditor.Open(path);

    /// <summary>Opens an existing Word document from in-memory bytes for fluent editing.</summary>
    public static WordTemplateEditor Edit(byte[] bytes) => WordTemplateEditor.Open(bytes);

    /// <summary>Opens an existing Word document from a stream for fluent editing.</summary>
    public static WordTemplateEditor Edit(Stream stream) => WordTemplateEditor.Open(stream);

    /// <summary>Reads a Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML) from a file path into a structured <see cref="WordReadDocument"/> DOM.</summary>
    public static WordReadDocument Read(string path) => WordDocumentReader.Read(path);

    /// <summary>Reads a Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML) from a byte array into a structured <see cref="WordReadDocument"/> DOM.</summary>
    public static WordReadDocument Read(byte[] bytes) => WordDocumentReader.Read(bytes);

    /// <summary>Reads a Word document (<c>.docx</c>, <c>.dotx</c>, or Flat OPC XML) from a stream into a structured <see cref="WordReadDocument"/> DOM.</summary>
    public static WordReadDocument Read(Stream stream) => WordDocumentReader.Read(stream);

    /// <summary>Merges multiple Word documents from disk into a single in-memory <c>.docx</c> package.</summary>
    public static byte[] Merge(IEnumerable<string> paths, WordMergeOptions? options = null) =>
        WordDocumentMerger.Merge(paths, options);

    /// <summary>Merges multiple in-memory Word documents into a single <c>.docx</c> package.</summary>
    public static byte[] Merge(IEnumerable<byte[]> documents, WordMergeOptions? options = null) =>
        WordDocumentMerger.Merge(documents, options);

    /// <summary>Merges multiple Word document streams into a single <c>.docx</c> package.</summary>
    public static byte[] Merge(IEnumerable<Stream> streams, WordMergeOptions? options = null) =>
        WordDocumentMerger.Merge(streams, options);

    /// <summary>Merges multiple Word documents on disk and saves the combined document to <paramref name="outputPath"/>.</summary>
    public static void MergeToFile(IEnumerable<string> inputPaths, string outputPath, WordMergeOptions? options = null) =>
        WordDocumentMerger.MergeToFile(inputPaths, outputPath, options);

    /// <summary>Reads all tracked change revisions (<c>&lt;w:ins&gt;</c> and <c>&lt;w:del&gt;</c>) in document order from an in-memory Word document.</summary>
    public static IReadOnlyList<WordTrackedRevision> ReadRevisions(byte[] docxBytes) =>
        WordTrackChangesService.ReadRevisions(docxBytes);

    /// <summary>Reads all tracked change revisions (<c>&lt;w:ins&gt;</c> and <c>&lt;w:del&gt;</c>) in document order from a Word file on disk.</summary>
    public static IReadOnlyList<WordTrackedRevision> ReadRevisions(string docxPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(docxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(docxPath);
        return WordTrackChangesService.ReadRevisions(File.ReadAllBytes(docxPath));
    }

    /// <summary>Records a tracked paragraph edit emitting ECMA-376 <c>&lt;w:del&gt;</c> and <c>&lt;w:ins&gt;</c> revision elements.</summary>
    public static byte[] RecordTrackedParagraphChange(
        byte[] docxBytes,
        int paragraphIndex,
        string newText,
        string author,
        DateTimeOffset timestampUtc) =>
        WordTrackChangesService.RecordTrackedParagraphChange(docxBytes, paragraphIndex, newText, author, timestampUtc);

    /// <summary>Applies granular accept/reject decisions to tracked revisions matching each <see cref="WordRevisionDecision.RevisionId"/>.</summary>
    public static byte[] ApplyRevisionDecisions(
        byte[] docxBytes,
        IReadOnlyList<WordRevisionDecision> decisions) =>
        WordTrackChangesService.ApplyDecisions(docxBytes, decisions);

    /// <summary>Accepts all tracked insertions and deletions in a Word document.</summary>
    public static byte[] AcceptAllRevisions(byte[] docxBytes) =>
        WordTrackChangesService.AcceptAll(docxBytes);

    /// <summary>Rejects all tracked insertions and deletions in a Word document.</summary>
    public static byte[] RejectAllRevisions(byte[] docxBytes) =>
        WordTrackChangesService.RejectAll(docxBytes);

    /// <summary>Reads all Structured Document Tag content controls (<c>w:sdt</c>) from an in-memory Word document.</summary>
    public static IReadOnlyList<WordReadContentControl> ReadContentControls(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).ContentControls;

    /// <summary>Reads all Structured Document Tag content controls (<c>w:sdt</c>) from a Word document file on disk.</summary>
    public static IReadOnlyList<WordReadContentControl> ReadContentControls(string docxPath) =>
        WordDocumentReader.Read(docxPath).ContentControls;

    /// <summary>Updates a Word content control matching <paramref name="tagOrAlias"/> and returns the updated package bytes.</summary>
    public static byte[] UpdateContentControl(byte[] docxBytes, string tagOrAlias, string value)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        return WordTemplateEditor.Open(docxBytes)
            .SetContentControlValue(tagOrAlias, value)
            .ToBytes();
    }

    /// <summary>Reads all parsed document sections (<c>w:sectPr</c>) from an in-memory Word document.</summary>
    public static IReadOnlyList<WordReadSection> ReadSections(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).Sections;

    /// <summary>Reads all parsed document sections (<c>w:sectPr</c>) from a Word document file on disk.</summary>
    public static IReadOnlyList<WordReadSection> ReadSections(string docxPath) =>
        WordDocumentReader.Read(docxPath).Sections;

    /// <summary>Reads all footnotes from <c>word/footnotes.xml</c> of an in-memory Word document.</summary>
    public static IReadOnlyList<WordReadFootnote> ReadFootnotes(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).Footnotes;

    /// <summary>Reads all endnotes from <c>word/endnotes.xml</c> of an in-memory Word document.</summary>
    public static IReadOnlyList<WordReadEndnote> ReadEndnotes(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).Endnotes;

    /// <summary>Reads all endnotes from <c>word/endnotes.xml</c> of a Word document stream.</summary>
    public static IReadOnlyList<WordReadEndnote> ReadEndnotes(Stream docxStream) =>
        WordDocumentReader.Read(docxStream).Endnotes;

    /// <summary>Reads typed custom file properties (<c>docProps/custom.xml</c>) from an in-memory Word document.</summary>
    public static IReadOnlyList<DocumentCustomProperty> ReadCustomProperties(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).CustomProperties;

    /// <summary>Reads extended application properties (<c>docProps/app.xml</c>) from an in-memory Word document.</summary>
    public static DocumentExtendedProperties? ReadExtendedProperties(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).ExtendedProperties;

    /// <summary>Reads modern threaded comments from an in-memory Word document.</summary>
    public static IReadOnlyList<WordReadThreadedCommentInfo> ReadThreadedComments(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).ThreadedComments;

    /// <summary>Appends a threaded reply to <paramref name="parentCommentId"/> and returns the updated document bytes.</summary>
    public static byte[] ReplyToComment(
        byte[] docxBytes,
        int parentCommentId,
        string author,
        string text,
        string? userId = null)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        return WordTemplateEditor.Open(docxBytes)
            .AddCommentReply(parentCommentId, author, text, userId: userId)
            .ToBytes();
    }

    /// <summary>Marks a Word comment thread as resolved or reopened and returns the updated document bytes.</summary>
    public static byte[] ResolveComment(byte[] docxBytes, int commentId, bool resolved = true)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        return WordTemplateEditor.Open(docxBytes)
            .ResolveComment(commentId, resolved)
            .ToBytes();
    }

    /// <summary>Reads all SmartArt diagrams embedded in an in-memory Word document.</summary>
    public static IReadOnlyList<WordReadSmartArtDiagram> ReadSmartArtDiagrams(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).SmartArtDiagrams;

    /// <summary>Reads all native DrawingML charts embedded in an in-memory Word document.</summary>
    public static IReadOnlyList<WordReadChart> ReadCharts(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).Charts;

    /// <summary>Reads all Office 2016+ Extended Charts embedded in an in-memory Word document.</summary>
    public static IReadOnlyList<WordReadExtendedChart> ReadExtendedCharts(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).ExtendedCharts;

    /// <summary>Reads comprehensive document settings from <c>word/settings.xml</c>.</summary>
    public static WordReadDocumentSettings? ReadDocumentSettings(byte[] docxBytes) =>
        WordDocumentReader.Read(docxBytes).DocumentSettings;

    /// <summary>Updates the text of a SmartArt node inside an in-memory Word document and returns the updated bytes.</summary>
    public static byte[] UpdateSmartArtNodeText(byte[] docxBytes, int nodeIndex, string newText, int diagramIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(docxBytes);
        return WordTemplateEditor.Open(docxBytes)
            .UpdateSmartArtNodeText(nodeIndex, newText, diagramIndex)
            .ToBytes();
    }

    /// <summary>Exports a Word document on disk to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(string path, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return ConvertToHtml(fs, options);
    }

    /// <summary>Exports an in-memory Word document to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(byte[] bytes, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var ms = new MemoryStream(bytes, writable: false);
        return ConvertToHtml(ms, options);
    }

    /// <summary>Exports a Word document stream to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(Stream stream, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        TemplatePackage pkg = OpenValidatedWordPackage(rawBytes, "HTML");
        return WordHtmlConverter.Convert(pkg, options ?? new OoxmlHtmlExportOptions());
    }

    /// <summary>Exports a Word document on disk and writes the resulting HTML5 file to <paramref name="outputHtmlPath"/>.</summary>
    public static void SaveAsHtml(string inputPath, string outputHtmlPath, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputHtmlPath);
        string html = ConvertToHtml(inputPath, options);
        string fullOutput = EnsureParentDirectory(outputHtmlPath);
        File.WriteAllText(fullOutput, html, Utf8NoBom);
    }

    /// <summary>Converts a Word document on disk into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(string path, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        DocumentCSharpExportOptions effective = ValidateCSharpOptions(options);
        return ConvertToCSharp(File.ReadAllBytes(path), effective);
    }

    /// <summary>Converts an in-memory Word document into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(byte[] bytes, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new InvalidDataException("Source document payload cannot be empty.");
        }

        DocumentCSharpExportOptions effective = ValidateCSharpOptions(options);
        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);
        TemplatePackage pkg = OpenValidatedWordPackage(rawBytes, "C#");
        return WordCSharpConverter.Convert(pkg, effective);
    }

    /// <summary>Converts a readable Word document stream into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(Stream stream, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return ConvertToCSharp(FlatOpcXmlConverter.ReadStreamBytes(stream), options);
    }

    /// <summary>Converts a Word file on disk into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(string inputPath, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(inputPath, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Converts in-memory Word bytes into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(byte[] bytes, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(bytes, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Converts a Word stream into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(Stream stream, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(stream, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Applies an <see cref="OoxmlTheme"/> to a Word document file and saves it to <paramref name="outputPath"/>.</summary>
    public static void ApplyThemeToFile(string inputPath, string outputPath, OoxmlTheme theme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(theme);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);

        TemplatePackage pkg = TemplatePackage.Open(inputPath, "word/document.xml");
        WordThemeApplier.ApplyToWord(pkg, theme);
        WordThemeApplier.SaveWordPackage(pkg, outputPath);
    }

    /// <summary>Applies a named theme preset or theme file path to a Word document file and saves it to <paramref name="outputPath"/>.</summary>
    public static void ApplyThemeToFile(string inputPath, string outputPath, string themePresetOrPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themePresetOrPath);
        ApplyThemeToFile(inputPath, outputPath, OoxmlThemeApplierShared.ResolveTheme(themePresetOrPath));
    }

    private static TemplatePackage OpenValidatedWordPackage(byte[] packageBytes, string targetLabel)
    {
        TemplatePackage pkg = TemplatePackage.Open(packageBytes, "[Content_Types].xml", trackOriginalBytes: false);
        if (OoxmlFormatCatalog.HasMacroParts(pkg.BinaryParts.Keys, pkg.XmlParts.GetValueOrDefault("[Content_Types].xml")) ||
            OoxmlFormatCatalog.HasMacroParts(pkg.XmlParts.Keys, null))
        {
            throw new NotSupportedException($"Macro-enabled OOXML packages cannot be exported to {targetLabel}.");
        }

        OoxmlDocumentKind kind = OoxmlPackageValidator.DetectDocumentKind(pkg.XmlParts);
        if (kind != OoxmlDocumentKind.Word)
        {
            throw new NotSupportedException($"Expected a WordprocessingML package for {targetLabel} export, but detected '{kind}'.");
        }

        return pkg;
    }

    private static DocumentCSharpExportOptions ValidateCSharpOptions(DocumentCSharpExportOptions? options)
    {
        DocumentCSharpExportOptions effective = options ?? new DocumentCSharpExportOptions();
        if (!effective.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        return effective;
    }

    private static string EnsureParentDirectory(string outputPath)
    {
        string fullOutput = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        return fullOutput;
    }
}
