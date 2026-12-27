using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using Morion.Document.Export;
using Morion.Document.Media;
using Morion.Document.Merge;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document;

/// <summary>
/// Unified fluent entry point for creating, editing, merging, validating, inspecting,
/// reading, form-filling, and exporting OOXML (.docx, .pptx, .xlsx) and PDF 1.7 / 2.0 documents.
/// </summary>
public static partial class MorionDocument
{
#pragma warning disable CA2255 // Ensures OoxmlCommon's theme package codec is registered when the umbrella assembly is loaded.
    [ModuleInitializer]
    internal static void InitializeOoxmlThemePackageCodec()
    {
        OoxmlThemePackageExtensions.EnsureRegistered();
    }
#pragma warning restore CA2255

    /// <summary>Creates a new fluent Word (<c>.docx</c> / <c>.dotx</c>) document builder.</summary>
    public static WordDocumentBuilder CreateWord() => new();

    /// <summary>Creates a new fluent PowerPoint (<c>.pptx</c> / <c>.potx</c> / <c>.ppsx</c>) presentation builder.</summary>
    public static PresentationBuilder CreatePresentation() => new();

    /// <summary>Creates a blank PowerPoint presentation template preconfigured with an optional theme preset and slide size.</summary>
    public static PresentationBuilder CreateBlankPresentationTemplate(
        string? themePresetOrPath = null,
        SlideSizePreset slideSize = SlideSizePreset.Widescreen16x9,
        string? title = null,
        string? author = null,
        bool includeStarterTitleSlide = false) =>
        PresentationBuilder.CreateBlankTemplate(themePresetOrPath, slideSize, title, author, includeStarterTitleSlide);

    /// <summary>Creates a new fluent Excel (<c>.xlsx</c> / <c>.xltx</c>) workbook builder.</summary>
    public static WorkbookBuilder CreateWorkbook() => new();

    /// <summary>Creates a new fluent PDF 1.7 / 2.0 document builder.</summary>
    public static PdfDocumentBuilder CreatePdf() => new();

    /// <summary>Opens a Word document or template (<c>.docx</c>, <c>.dotx</c>, Flat OPC <c>.xml</c>) from disk for editing.</summary>
    public static WordTemplateEditor OpenWordTemplate(string path) => WordTemplateEditor.Open(path);

    /// <summary>Opens a Word document or template from in-memory bytes for editing.</summary>
    public static WordTemplateEditor OpenWordTemplate(byte[] bytes) => WordTemplateEditor.Open(bytes);

    /// <summary>Opens a Word document or template from a stream for editing.</summary>
    public static WordTemplateEditor OpenWordTemplate(Stream stream) => WordTemplateEditor.Open(stream);

    /// <summary>Opens a PowerPoint presentation or template (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>) from disk for editing.</summary>
    public static PresentationTemplateEditor OpenPresentationTemplate(string path) => PresentationTemplateEditor.Open(path);

    /// <summary>Opens a PowerPoint presentation or template from in-memory bytes for editing.</summary>
    public static PresentationTemplateEditor OpenPresentationTemplate(byte[] bytes) => PresentationTemplateEditor.Open(bytes);

    /// <summary>Opens a PowerPoint presentation or template from a stream for editing.</summary>
    public static PresentationTemplateEditor OpenPresentationTemplate(Stream stream) => PresentationTemplateEditor.Open(stream);

    /// <summary>Opens an Excel workbook or template (<c>.xlsx</c>, <c>.xltx</c>) from disk for editing.</summary>
    public static WorkbookTemplateEditor OpenWorkbookTemplate(string path) => WorkbookTemplateEditor.Open(path);

    /// <summary>Opens an Excel workbook or template from in-memory bytes for editing.</summary>
    public static WorkbookTemplateEditor OpenWorkbookTemplate(byte[] bytes) => WorkbookTemplateEditor.Open(bytes);

    /// <summary>Opens an Excel workbook or template from a stream for editing.</summary>
    public static WorkbookTemplateEditor OpenWorkbookTemplate(Stream stream) => WorkbookTemplateEditor.Open(stream);

    /// <summary>Opens an existing Word document from disk for fluent editing (alias of <see cref="OpenWordTemplate(string)"/>).</summary>
    public static WordTemplateEditor EditWord(string path) => WordTemplateEditor.Open(path);

    /// <summary>Opens an existing Word document from in-memory bytes for fluent editing.</summary>
    public static WordTemplateEditor EditWord(byte[] bytes) => WordTemplateEditor.Open(bytes);

    /// <summary>Opens an existing Word document from a stream for fluent editing.</summary>
    public static WordTemplateEditor EditWord(Stream stream) => WordTemplateEditor.Open(stream);

    /// <summary>Opens an existing PowerPoint presentation from disk for fluent editing.</summary>
    public static PresentationTemplateEditor EditPresentation(string path) => PresentationTemplateEditor.Open(path);

    /// <summary>Opens an existing PowerPoint presentation from in-memory bytes for fluent editing.</summary>
    public static PresentationTemplateEditor EditPresentation(byte[] bytes) => PresentationTemplateEditor.Open(bytes);

    /// <summary>Opens an existing PowerPoint presentation from a stream for fluent editing.</summary>
    public static PresentationTemplateEditor EditPresentation(Stream stream) => PresentationTemplateEditor.Open(stream);

    /// <summary>Opens an existing Excel workbook from disk for fluent editing.</summary>
    public static WorkbookTemplateEditor EditWorkbook(string path) => WorkbookTemplateEditor.Open(path);

    /// <summary>Opens an existing Excel workbook from in-memory bytes for fluent editing.</summary>
    public static WorkbookTemplateEditor EditWorkbook(byte[] bytes) => WorkbookTemplateEditor.Open(bytes);

    /// <summary>Opens an existing Excel workbook from a stream for fluent editing.</summary>
    public static WorkbookTemplateEditor EditWorkbook(Stream stream) => WorkbookTemplateEditor.Open(stream);

    /// <summary>Merges multiple Word documents from disk into a single in-memory <c>.docx</c> package.</summary>
    public static byte[] MergeWord(IEnumerable<string> paths, WordMergeOptions? options = null) =>
        WordDocumentMerger.Merge(paths, options);

    /// <summary>Merges multiple in-memory Word documents into a single <c>.docx</c> package.</summary>
    public static byte[] MergeWord(IEnumerable<byte[]> documents, WordMergeOptions? options = null) =>
        WordDocumentMerger.Merge(documents, options);

    /// <summary>Merges multiple Word document streams into a single <c>.docx</c> package.</summary>
    public static byte[] MergeWord(IEnumerable<Stream> streams, WordMergeOptions? options = null) =>
        WordDocumentMerger.Merge(streams, options);

    /// <summary>Merges multiple Word documents on disk and saves the combined document to <paramref name="outputPath"/>.</summary>
    public static void MergeWordToFile(IEnumerable<string> inputPaths, string outputPath, WordMergeOptions? options = null) =>
        WordDocumentMerger.MergeToFile(inputPaths, outputPath, options);

    /// <summary>Merges multiple PowerPoint presentations from disk into a single in-memory <c>.pptx</c> package.</summary>
    public static byte[] MergePresentations(IEnumerable<string> paths, PresentationMergeOptions? options = null) =>
        PresentationMerger.Merge(paths, options);

    /// <summary>Merges multiple in-memory PowerPoint presentations into a single <c>.pptx</c> package.</summary>
    public static byte[] MergePresentations(IEnumerable<byte[]> presentations, PresentationMergeOptions? options = null) =>
        PresentationMerger.Merge(presentations, options);

    /// <summary>Merges multiple PowerPoint presentation streams into a single <c>.pptx</c> package.</summary>
    public static byte[] MergePresentations(IEnumerable<Stream> streams, PresentationMergeOptions? options = null) =>
        PresentationMerger.Merge(streams, options);

    /// <summary>Merges multiple PowerPoint presentations on disk and saves the combined deck to <paramref name="outputPath"/>.</summary>
    public static void MergePresentationsToFile(IEnumerable<string> inputPaths, string outputPath, PresentationMergeOptions? options = null) =>
        PresentationMerger.MergeToFile(inputPaths, outputPath, options);

    /// <summary>Merges multiple Excel workbooks from disk into a single in-memory <c>.xlsx</c> package.</summary>
    public static byte[] MergeWorkbooks(IEnumerable<string> paths, WorkbookMergeOptions? options = null) =>
        WorkbookMerger.Merge(paths, options);

    /// <summary>Merges multiple in-memory Excel workbooks into a single <c>.xlsx</c> package.</summary>
    public static byte[] MergeWorkbooks(IEnumerable<byte[]> workbooks, WorkbookMergeOptions? options = null) =>
        WorkbookMerger.Merge(workbooks, options);

    /// <summary>Merges multiple Excel workbook streams into a single <c>.xlsx</c> package.</summary>
    public static byte[] MergeWorkbooks(IEnumerable<Stream> streams, WorkbookMergeOptions? options = null) =>
        WorkbookMerger.Merge(streams, options);

    /// <summary>Merges multiple Excel workbooks on disk and saves the combined workbook to <paramref name="outputPath"/>.</summary>
    public static void MergeWorkbooksToFile(IEnumerable<string> inputPaths, string outputPath, WorkbookMergeOptions? options = null) =>
        WorkbookMerger.MergeToFile(inputPaths, outputPath, options);

    /// <summary>Extracts all valid embedded media images from an OOXML package on disk.</summary>
    public static IReadOnlyList<OoxmlExtractedImage> ExtractImages(string path) =>
        OoxmlImageExtractor.Extract(path);

    /// <summary>Extracts all valid embedded media images from an in-memory OOXML package.</summary>
    public static IReadOnlyList<OoxmlExtractedImage> ExtractImages(byte[] bytes) =>
        OoxmlImageExtractor.Extract(bytes);

    /// <summary>Extracts all valid embedded media images from an OOXML package stream.</summary>
    public static IReadOnlyList<OoxmlExtractedImage> ExtractImages(Stream stream) =>
        OoxmlImageExtractor.Extract(stream);

    /// <summary>Extracts all valid embedded media images from <paramref name="packagePath"/> into <paramref name="outputDirectory"/>.</summary>
    public static IReadOnlyList<OoxmlExtractedImageFile> ExtractImagesToDirectory(
        string packagePath,
        string outputDirectory,
        bool overwrite = true) =>
        OoxmlImageExtractor.ExtractToDirectory(packagePath, outputDirectory, overwrite);

    /// <summary>Compresses embedded raster media inside an in-memory OOXML package and returns the updated package with a compression report.</summary>
    public static (byte[] Bytes, OoxmlImageCompressionReport Report) CompressImages(
        byte[] packageBytes,
        OoxmlImageCompressionOptions? options = null) =>
        OoxmlImageCompressor.Compress(packageBytes, options);

    /// <summary>Compresses embedded raster media inside <paramref name="inputPath"/> and saves the optimized package to <paramref name="outputPath"/>.</summary>
    public static OoxmlImageCompressionReport CompressImages(
        string inputPath,
        string outputPath,
        OoxmlImageCompressionOptions? options = null) =>
        OoxmlImageCompressor.Compress(inputPath, outputPath, options);

    /// <summary>Exports an OOXML document on disk to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(string path, OoxmlHtmlExportOptions? options = null) =>
        OoxmlHtmlExporter.ConvertToHtml(path, options);

    /// <summary>Exports an in-memory OOXML document to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(byte[] bytes, OoxmlHtmlExportOptions? options = null) =>
        OoxmlHtmlExporter.ConvertToHtml(bytes, options);

    /// <summary>Exports an OOXML document stream to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(Stream stream, OoxmlHtmlExportOptions? options = null) =>
        OoxmlHtmlExporter.ConvertToHtml(stream, options);

    /// <summary>Exports an OOXML document on disk and writes the resulting HTML5 file to <paramref name="outputHtmlPath"/>.</summary>
    public static void SaveAsHtml(string inputPath, string outputHtmlPath, OoxmlHtmlExportOptions? options = null) =>
        OoxmlHtmlExporter.SaveAsHtml(inputPath, outputHtmlPath, options);

    /// <summary>Converts an OOXML document on disk directly to PDF bytes.</summary>
    public static byte[] ConvertToPdf(string path, OoxmlPdfExportOptions? options = null) =>
        OoxmlPdfExporter.ConvertToPdf(path, options);

    /// <summary>Converts an in-memory OOXML document directly to PDF bytes.</summary>
    public static byte[] ConvertToPdf(byte[] bytes, OoxmlPdfExportOptions? options = null) =>
        OoxmlPdfExporter.ConvertToPdf(bytes, options);

    /// <summary>Converts an OOXML document stream directly to PDF bytes.</summary>
    public static byte[] ConvertToPdf(Stream stream, OoxmlPdfExportOptions? options = null) =>
        OoxmlPdfExporter.ConvertToPdf(stream, options);

    /// <summary>Converts an OOXML document on disk and saves the resulting PDF to <paramref name="outputPdfPath"/>.</summary>
    public static void SaveAsPdf(string inputPath, string outputPdfPath, OoxmlPdfExportOptions? options = null) =>
        OoxmlPdfExporter.SaveAsPdf(inputPath, outputPdfPath, options);

    /// <summary>Inspects structural metadata, encryption state, and page statistics of a PDF file on disk.</summary>
    public static PdfInspectionReport InspectPdf(string path) =>
        PdfPackageInspector.Inspect(path);

    /// <summary>Inspects structural metadata, encryption state, and page statistics of an in-memory PDF document.</summary>
    public static PdfInspectionReport InspectPdf(byte[] bytes) =>
        PdfPackageInspector.Inspect(bytes);

    /// <summary>Inspects structural metadata, encryption state, and page statistics of a PDF stream.</summary>
    public static PdfInspectionReport InspectPdf(Stream stream) =>
        PdfPackageInspector.Inspect(stream);

    /// <summary>Opens a PDF 1.4–2.0 document from disk for object inspection, text extraction, and form reading.</summary>
    public static PdfReaderDocument OpenPdf(string path, PdfReadOptions? options = null) =>
        PdfReaderDocument.Open(path, options);

    /// <summary>Opens a PDF 1.4–2.0 document from in-memory bytes.</summary>
    public static PdfReaderDocument OpenPdf(byte[] bytes, PdfReadOptions? options = null) =>
        PdfReaderDocument.Open(bytes, options);

    /// <summary>Opens a PDF 1.4–2.0 document from a stream.</summary>
    public static PdfReaderDocument OpenPdf(Stream stream, PdfReadOptions? options = null) =>
        PdfReaderDocument.Open(stream, options);

    /// <summary>Extracts all readable text from a PDF file on disk.</summary>
    public static string ExtractPdfText(string path, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(path, options);
        return doc.ExtractAllText();
    }

    /// <summary>Extracts all readable text from an in-memory PDF document.</summary>
    public static string ExtractPdfText(byte[] bytes, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(bytes, options);
        return doc.ExtractAllText();
    }

    /// <summary>Extracts all readable text from a PDF stream.</summary>
    public static string ExtractPdfText(Stream stream, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(stream, options);
        return doc.ExtractAllText();
    }

    /// <summary>Reads all interactive AcroForm field definitions from a PDF file on disk.</summary>
    public static IReadOnlyList<PdfFormFieldDefinition> GetPdfFormFields(string path, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(path, options);
        return PdfAcroFormParser.Parse(doc);
    }

    /// <summary>Reads all interactive AcroForm field definitions from an in-memory PDF document.</summary>
    public static IReadOnlyList<PdfFormFieldDefinition> GetPdfFormFields(byte[] bytes, PdfReadOptions? options = null) =>
        PdfAcroFormParser.Parse(bytes, options);

    /// <summary>Reads all interactive AcroForm field definitions from a PDF stream.</summary>
    public static IReadOnlyList<PdfFormFieldDefinition> GetPdfFormFields(Stream stream, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(stream, options);
        return PdfAcroFormParser.Parse(doc);
    }

    /// <summary>Fills (and optionally flattens) AcroForm fields in a PDF file on disk and returns the resulting PDF bytes.</summary>
    public static byte[] FillPdfForm(
        string path, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null) =>
        PdfAcroFormFiller.Fill(path, fieldValues, options);

    /// <summary>Fills (and optionally flattens) AcroForm fields in an in-memory PDF document and returns the resulting PDF bytes.</summary>
    public static byte[] FillPdfForm(
        byte[] bytes, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null) =>
        PdfAcroFormFiller.Fill(bytes, fieldValues, options);

    /// <summary>Fills (and optionally flattens) AcroForm fields in a PDF stream and returns the resulting PDF bytes.</summary>
    public static byte[] FillPdfForm(
        Stream stream, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null) =>
        PdfAcroFormFiller.Fill(stream, fieldValues, options);

    /// <summary>Fills AcroForm fields in <paramref name="inputPath"/> and saves the resulting PDF to <paramref name="outputPath"/>.</summary>
    public static void FillPdfFormToFile(
        string inputPath, string outputPath, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null) =>
        PdfAcroFormFiller.FillToFile(inputPath, outputPath, fieldValues, options);

    /// <summary>Validates OPC structure, relationships, macro exclusions, and ECMA-376 XML rules for an OOXML file on disk.</summary>
    public static OoxmlValidationReport Validate(string path) =>
        OoxmlPackageValidator.Validate(path);

    /// <summary>Validates OPC structure, relationships, macro exclusions, and ECMA-376 XML rules for an OOXML stream.</summary>
    public static OoxmlValidationReport Validate(Stream stream, OoxmlDocumentKind? expectedKind = null) =>
        OoxmlPackageValidator.Validate(stream, expectedKind);

    /// <summary>Inspects metadata, part inventory, statistics, and plain text preview of an OOXML file on disk.</summary>
    public static OoxmlInspectionReport Inspect(string path) =>
        OoxmlPackageInspector.Inspect(path);

    /// <summary>Inspects metadata, part inventory, statistics, and plain text preview of an OOXML stream.</summary>
    public static OoxmlInspectionReport Inspect(Stream stream) =>
        OoxmlPackageInspector.Inspect(stream);

    /// <summary>Inspects slide-by-slide shapes, bounds, text, and speaker notes for a PowerPoint file on disk.</summary>
    public static PresentationSlidesInspectionReport InspectPresentationSlides(string path) =>
        OoxmlPackageInspector.InspectPresentationSlides(path);

    /// <summary>Inspects slide-by-slide shapes, bounds, text, and speaker notes for an in-memory PowerPoint deck.</summary>
    public static PresentationSlidesInspectionReport InspectPresentationSlides(byte[] bytes) =>
        OoxmlPackageInspector.InspectPresentationSlides(bytes);

    /// <summary>Inspects slide-by-slide shapes, bounds, text, and speaker notes for a PowerPoint stream.</summary>
    public static PresentationSlidesInspectionReport InspectPresentationSlides(Stream stream) =>
        OoxmlPackageInspector.InspectPresentationSlides(stream);

    /// <summary>Runs deterministic layout, overflow, safe-margin, and WCAG contrast auditing on a PowerPoint file on disk.</summary>
    public static PresentationLayoutAuditReport AuditPresentationLayout(string path) =>
        PresentationLayoutAuditor.Audit(path);

    /// <summary>Runs deterministic layout, overflow, safe-margin, and WCAG contrast auditing on an in-memory PowerPoint deck.</summary>
    public static PresentationLayoutAuditReport AuditPresentationLayout(byte[] bytes) =>
        PresentationLayoutAuditor.Audit(bytes);

    /// <summary>Runs deterministic layout, overflow, safe-margin, and WCAG contrast auditing on a PowerPoint stream.</summary>
    public static PresentationLayoutAuditReport AuditPresentationLayout(Stream stream) =>
        PresentationLayoutAuditor.Audit(stream);

    /// <summary>Extracts plain text content from an OOXML document on disk.</summary>
    public static string ExtractText(string path) =>
        OoxmlPackageInspector.ExtractText(path);

    /// <summary>Extracts plain text content from an OOXML document stream.</summary>
    public static string ExtractText(Stream stream) =>
        OoxmlPackageInspector.ExtractText(stream);

    /// <summary>Creates a fluent builder for defining a custom <see cref="OoxmlTheme"/>.</summary>
    public static OoxmlThemeBuilder CreateTheme(string name = "Custom") =>
        OoxmlTheme.Create(name);

    /// <summary>Retrieves a built-in <see cref="OoxmlTheme"/> preset by name.</summary>
    public static OoxmlTheme GetThemePreset(string name) =>
        OoxmlTheme.FromPreset(name);

    /// <summary>Lists all available built-in <see cref="OoxmlTheme"/> preset names.</summary>
    public static IReadOnlyList<string> ListThemePresets() =>
        OoxmlThemePresets.ListNames();

    /// <summary>Loads an <see cref="OoxmlTheme"/> from a <c>.thmx</c>, <c>.json</c>, or DrawingML theme <c>.xml</c> file.</summary>
    public static OoxmlTheme LoadTheme(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        return OoxmlTheme.Load(path);
    }

    /// <summary>Extracts the DrawingML <see cref="OoxmlTheme"/> embedded inside an Office file or standalone theme file on disk.</summary>
    public static OoxmlTheme ExtractTheme(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        byte[] bytes = File.ReadAllBytes(path);
        if (string.Equals(Path.GetExtension(path), ".xml", StringComparison.OrdinalIgnoreCase) &&
            !FlatOpcXmlConverter.IsFlatOpcXml(bytes))
        {
            return OoxmlTheme.Load(path);
        }

        return ExtractTheme(bytes);
    }

    /// <summary>Extracts the DrawingML <see cref="OoxmlTheme"/> embedded inside an in-memory OOXML or Flat OPC package.</summary>
    public static OoxmlTheme ExtractTheme(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        byte[] packageBytes = FlatOpcXmlConverter.IsFlatOpcXml(bytes)
            ? FlatOpcXmlConverter.FromFlatOpcXml(bytes)
            : bytes;

        TemplatePackage pkg = TemplatePackage.Open(packageBytes, string.Empty);
        if (!pkg.XmlParts.ContainsKey("ppt/presentation.xml") &&
            SingleSlidePackageCodec.FindSldxSlidePart(pkg.XmlParts) is not null &&
            !pkg.XmlParts.ContainsKey("word/document.xml") &&
            !pkg.XmlParts.ContainsKey("xl/workbook.xml"))
        {
            packageBytes = SingleSlidePackageCodec.ConvertSldxToPptx(packageBytes);
        }

        return OoxmlThemeXmlCodec.ExtractThemeFromPackage(packageBytes);
    }

    /// <summary>Extracts the DrawingML <see cref="OoxmlTheme"/> embedded inside an OOXML or Flat OPC stream.</summary>
    public static OoxmlTheme ExtractTheme(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return ExtractTheme(copy.ToArray());
    }

    /// <summary>Serializes an <see cref="OoxmlTheme"/> to a JSON file on disk.</summary>
    public static void ExportThemeToJson(OoxmlTheme theme, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        theme.SaveJson(outputPath);
    }

    /// <summary>Serializes an <see cref="OoxmlTheme"/> to an Office <c>.thmx</c> theme package on disk.</summary>
    public static void ExportThemeToThmx(OoxmlTheme theme, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(theme);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        theme.SaveThmx(outputPath);
    }

    /// <summary>Extracts the theme from <paramref name="sourceOfficePath"/> and saves it as <c>.json</c> or <c>.thmx</c>.</summary>
    public static void ExtractAndExportTheme(string sourceOfficePath, string outputThemePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceOfficePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputThemePath);
        OoxmlTheme theme = ExtractTheme(sourceOfficePath);
        string ext = Path.GetExtension(outputThemePath);
        if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
        {
            theme.SaveJson(outputThemePath);
            return;
        }

        if (string.Equals(ext, ".thmx", StringComparison.OrdinalIgnoreCase))
        {
            theme.SaveThmx(outputThemePath);
            return;
        }

        throw new NotSupportedException(
            $"Unsupported theme export extension '{ext}'. Expected '.json' or '.thmx'.");
    }

    /// <summary>Applies an <see cref="OoxmlTheme"/> to an existing Office document and writes the themed document to <paramref name="outputPath"/>.</summary>
    public static void ApplyTheme(string inputPath, string outputPath, OoxmlTheme theme) =>
        OoxmlThemeApplier.ApplyThemeToFile(inputPath, outputPath, theme);

    /// <summary>Applies a named theme preset or theme file path to an existing Office document and writes it to <paramref name="outputPath"/>.</summary>
    public static void ApplyTheme(string inputPath, string outputPath, string themePresetOrPath) =>
        OoxmlThemeApplier.ApplyThemeToFile(inputPath, outputPath, themePresetOrPath);

    /// <summary>Creates an editable Word document instance initialized from a template file on disk.</summary>
    public static WordTemplateEditor CreateWordFromTemplate(string path) =>
        WordTemplateEditor.Open(path);

    /// <summary>Creates an editable Word document instance initialized from in-memory template bytes.</summary>
    public static WordTemplateEditor CreateWordFromTemplate(byte[] bytes) =>
        WordTemplateEditor.Open(bytes);

    /// <summary>Creates an editable Word document instance initialized from a template stream.</summary>
    public static WordTemplateEditor CreateWordFromTemplate(Stream stream) =>
        WordTemplateEditor.Open(stream);

    /// <summary>Creates an editable PowerPoint presentation initialized from a template file on disk.</summary>
    public static PresentationTemplateEditor CreatePresentationFromTemplate(string path) =>
        PresentationTemplateEditor.Open(path);

    /// <summary>Creates an editable PowerPoint presentation initialized from in-memory template bytes.</summary>
    public static PresentationTemplateEditor CreatePresentationFromTemplate(byte[] bytes) =>
        PresentationTemplateEditor.Open(bytes);

    /// <summary>Creates an editable PowerPoint presentation initialized from a template stream.</summary>
    public static PresentationTemplateEditor CreatePresentationFromTemplate(Stream stream) =>
        PresentationTemplateEditor.Open(stream);

    /// <summary>Creates an editable Excel workbook initialized from a template file on disk.</summary>
    public static WorkbookTemplateEditor CreateWorkbookFromTemplate(string path) =>
        WorkbookTemplateEditor.Open(path);

    /// <summary>Creates an editable Excel workbook initialized from in-memory template bytes.</summary>
    public static WorkbookTemplateEditor CreateWorkbookFromTemplate(byte[] bytes) =>
        WorkbookTemplateEditor.Open(bytes);

    /// <summary>Creates an editable Excel workbook initialized from a template stream.</summary>
    public static WorkbookTemplateEditor CreateWorkbookFromTemplate(Stream stream) =>
        WorkbookTemplateEditor.Open(stream);

    /// <summary>Exports an existing Word, PowerPoint, or Excel document as its corresponding template format (<c>.dotx</c>, <c>.potx</c>, <c>.xltx</c>).</summary>
    public static void ExportAsTemplate(string inputDocPath, string outputTemplatePath, OoxmlTheme? applyTheme = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputDocPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputTemplatePath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputDocPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputTemplatePath);

        TemplatePackage pkg = TemplatePackage.Open(inputDocPath, string.Empty);
        if (pkg.XmlParts.ContainsKey("word/document.xml"))
        {
            var editor = new WordTemplateEditor(pkg);
            if (applyTheme is not null) editor.ApplyTheme(applyTheme);
            editor.SaveAsTemplate(outputTemplatePath);
            return;
        }

        if (pkg.XmlParts.ContainsKey("ppt/presentation.xml"))
        {
            var editor = new PresentationTemplateEditor(pkg);
            if (applyTheme is not null) editor.ApplyTheme(applyTheme);
            editor.SaveAsTemplate(outputTemplatePath);
            return;
        }

        if (SingleSlidePackageCodec.FindSldxSlidePart(pkg.XmlParts) is not null)
        {
            PresentationTemplateEditor editor = PresentationTemplateEditor.Open(inputDocPath);
            if (applyTheme is not null) editor.ApplyTheme(applyTheme);
            editor.SaveAsTemplate(outputTemplatePath);
            return;
        }

        if (pkg.XmlParts.ContainsKey("xl/workbook.xml"))
        {
            var editor = new WorkbookTemplateEditor(pkg);
            if (applyTheme is not null) editor.ApplyTheme(applyTheme);
            editor.SaveAsTemplate(outputTemplatePath);
            return;
        }

        throw new NotSupportedException($"Unsupported Office document for template export: '{inputDocPath}'.");
    }

    /// <summary>Converts a ZIP-based Word package (<c>.docx</c> / <c>.dotx</c>) to single-file Word Flat OPC XML (<c>.xml</c>).</summary>
    public static void ConvertWordToFlatOpcXml(string inputPath, string outputXmlPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputXmlPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputXmlPath);
        WordTemplateEditor.Open(inputPath).SaveAsFlatOpcXml(outputXmlPath);
    }

    /// <summary>Converts a Word Flat OPC XML (<c>.xml</c>) file to a ZIP-based Word package (<c>.docx</c> or <c>.dotx</c>).</summary>
    public static void ConvertFlatOpcXmlToWord(string inputXmlPath, string outputDocxOrDotxPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputXmlPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDocxOrDotxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputXmlPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputDocxOrDotxPath);
        WordTemplateEditor.Open(inputXmlPath).Save(outputDocxOrDotxPath);
    }

    /// <summary>Exports an existing PowerPoint presentation as a PowerPoint Slide Show (<c>.ppsx</c>).</summary>
    public static void ExportPresentationAsSlideShow(string inputPath, string outputPpsxPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPpsxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPpsxPath);
        PresentationTemplateEditor.Open(inputPath).SaveAsSlideShow(outputPpsxPath);
    }

    /// <summary>Exports a single 1-based slide from a PowerPoint presentation as a standalone <c>.sldx</c> package.</summary>
    public static void ExportSlideAsSldx(string presentationPath, int slide1Based, string outputSldxPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presentationPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputSldxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(presentationPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputSldxPath);
        PresentationTemplateEditor.Open(presentationPath).ExportSlideToSldx(slide1Based, outputSldxPath);
    }

    /// <summary>Converts a standalone single-slide <c>.sldx</c> package into a full PowerPoint presentation (<c>.pptx</c>).</summary>
    public static void ConvertSldxToPresentation(string sldxPath, string outputPptxPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sldxPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPptxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(sldxPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPptxPath);
        PresentationTemplateEditor.Open(sldxPath).Save(outputPptxPath);
    }
}
