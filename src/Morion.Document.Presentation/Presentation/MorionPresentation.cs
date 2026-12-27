using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Morion.Document.Export;
using Morion.Document.Merge;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Presentation;

/// <summary>
/// Standalone fluent entry point for creating, editing, reading, inspecting, auditing, merging,
/// applying themes, and exporting PresentationML (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>)
/// presentations without referencing the umbrella <c>Morion.Document</c> package.
/// </summary>
public static partial class MorionPresentation
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Creates a new fluent PowerPoint (<c>.pptx</c> / <c>.potx</c> / <c>.ppsx</c>) presentation builder.</summary>
    public static PresentationBuilder Create() => new();

    /// <summary>Creates a blank PowerPoint presentation template preconfigured with an optional theme preset and slide size.</summary>
    public static PresentationBuilder CreateBlankTemplate(
        string? themePresetOrPath = null,
        SlideSizePreset slideSize = SlideSizePreset.Widescreen16x9,
        string? title = null,
        string? author = null,
        bool includeStarterTitleSlide = false) =>
        PresentationBuilder.CreateBlankTemplate(themePresetOrPath, slideSize, title, author, includeStarterTitleSlide);

    /// <summary>Opens a PowerPoint presentation or template (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>) from disk for editing.</summary>
    public static PresentationTemplateEditor OpenTemplate(string path) => PresentationTemplateEditor.Open(path);

    /// <summary>Opens a PowerPoint presentation or template from in-memory bytes for editing.</summary>
    public static PresentationTemplateEditor OpenTemplate(byte[] bytes) => PresentationTemplateEditor.Open(bytes);

    /// <summary>Opens a PowerPoint presentation or template from a stream for editing.</summary>
    public static PresentationTemplateEditor OpenTemplate(Stream stream) => PresentationTemplateEditor.Open(stream);

    /// <summary>Opens an existing PowerPoint presentation from disk for fluent editing.</summary>
    public static PresentationTemplateEditor Edit(string path) => PresentationTemplateEditor.Open(path);

    /// <summary>Opens an existing PowerPoint presentation from in-memory bytes for fluent editing.</summary>
    public static PresentationTemplateEditor Edit(byte[] bytes) => PresentationTemplateEditor.Open(bytes);

    /// <summary>Opens an existing PowerPoint presentation from a stream for fluent editing.</summary>
    public static PresentationTemplateEditor Edit(Stream stream) => PresentationTemplateEditor.Open(stream);

    /// <summary>Reads a PowerPoint presentation from a file path into a structured <see cref="PresentationReadDocument"/> DOM.</summary>
    public static PresentationReadDocument Read(string path) => PresentationReader.Read(path);

    /// <summary>Reads a PowerPoint presentation from an in-memory byte array into a structured <see cref="PresentationReadDocument"/> DOM.</summary>
    public static PresentationReadDocument Read(byte[] bytes) => PresentationReader.Read(bytes);

    /// <summary>Reads a PowerPoint presentation from a stream into a structured <see cref="PresentationReadDocument"/> DOM.</summary>
    public static PresentationReadDocument Read(Stream stream) => PresentationReader.Read(stream);

    /// <summary>Inspects slide-by-slide shapes, bounds, text, and speaker notes for a PowerPoint file on disk.</summary>
    public static PresentationSlidesInspectionReport InspectSlides(string path) =>
        PresentationSlideInspector.InspectPresentationSlides(path);

    /// <summary>Inspects slide-by-slide shapes, bounds, text, and speaker notes for an in-memory PowerPoint deck.</summary>
    public static PresentationSlidesInspectionReport InspectSlides(byte[] bytes) =>
        PresentationSlideInspector.InspectPresentationSlides(bytes);

    /// <summary>Inspects slide-by-slide shapes, bounds, text, and speaker notes for a PowerPoint stream.</summary>
    public static PresentationSlidesInspectionReport InspectSlides(Stream stream) =>
        PresentationSlideInspector.InspectPresentationSlides(stream);

    /// <summary>Runs deterministic layout, overflow, safe-margin, and WCAG contrast auditing on a PowerPoint file on disk.</summary>
    public static PresentationLayoutAuditReport AuditLayout(string path) => PresentationLayoutAuditor.Audit(path);

    /// <summary>Runs deterministic layout, overflow, safe-margin, and WCAG contrast auditing on an in-memory PowerPoint deck.</summary>
    public static PresentationLayoutAuditReport AuditLayout(byte[] bytes) => PresentationLayoutAuditor.Audit(bytes);

    /// <summary>Runs deterministic layout, overflow, safe-margin, and WCAG contrast auditing on a PowerPoint stream.</summary>
    public static PresentationLayoutAuditReport AuditLayout(Stream stream) => PresentationLayoutAuditor.Audit(stream);

    /// <summary>Merges multiple PowerPoint presentations from disk into a single in-memory <c>.pptx</c> package.</summary>
    public static byte[] Merge(IEnumerable<string> paths, PresentationMergeOptions? options = null) =>
        PresentationMerger.Merge(paths, options);

    /// <summary>Merges multiple in-memory PowerPoint presentations into a single <c>.pptx</c> package.</summary>
    public static byte[] Merge(IEnumerable<byte[]> presentations, PresentationMergeOptions? options = null) =>
        PresentationMerger.Merge(presentations, options);

    /// <summary>Merges multiple PowerPoint presentation streams into a single <c>.pptx</c> package.</summary>
    public static byte[] Merge(IEnumerable<Stream> streams, PresentationMergeOptions? options = null) =>
        PresentationMerger.Merge(streams, options);

    /// <summary>Merges multiple PowerPoint presentations on disk and saves the combined deck to <paramref name="outputPath"/>.</summary>
    public static void MergeToFile(IEnumerable<string> inputPaths, string outputPath, PresentationMergeOptions? options = null) =>
        PresentationMerger.MergeToFile(inputPaths, outputPath, options);

    /// <summary>Exports a PowerPoint presentation on disk to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(string path, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return ConvertToHtml(fs, options);
    }

    /// <summary>Exports an in-memory PowerPoint presentation to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(byte[] bytes, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var ms = new MemoryStream(bytes, writable: false);
        return ConvertToHtml(ms, options);
    }

    /// <summary>Exports a PowerPoint presentation stream to a responsive HTML5 string.</summary>
    public static string ConvertToHtml(Stream stream, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        TemplatePackage pkg = OpenValidatedPresentationPackage(rawBytes, "HTML");
        return PresentationHtmlConverter.Convert(pkg, options ?? new OoxmlHtmlExportOptions());
    }

    /// <summary>Exports a PowerPoint presentation on disk and writes the resulting HTML5 file to <paramref name="outputHtmlPath"/>.</summary>
    public static void SaveAsHtml(string inputPath, string outputHtmlPath, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputHtmlPath);
        string html = ConvertToHtml(inputPath, options);
        string fullOutput = EnsureParentDirectory(outputHtmlPath);
        File.WriteAllText(fullOutput, html, Utf8NoBom);
    }

    /// <summary>Converts a PowerPoint presentation on disk into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(string path, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        DocumentCSharpExportOptions effective = ValidateCSharpOptions(options);
        return ConvertToCSharp(File.ReadAllBytes(path), effective);
    }

    /// <summary>Converts an in-memory PowerPoint presentation into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(byte[] bytes, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new InvalidDataException("Source document payload cannot be empty.");
        }

        DocumentCSharpExportOptions effective = ValidateCSharpOptions(options);
        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);
        TemplatePackage pkg = OpenValidatedPresentationPackage(rawBytes, "C#");
        return PresentationCSharpConverter.Convert(pkg, effective);
    }

    /// <summary>Converts a readable PowerPoint stream into fluent <c>Morion.Document</c> C# source code.</summary>
    public static DocumentCSharpExportResult ConvertToCSharp(Stream stream, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return ConvertToCSharp(FlatOpcXmlConverter.ReadStreamBytes(stream), options);
    }

    /// <summary>Converts a PowerPoint file on disk into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(string inputPath, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(inputPath, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Converts in-memory PowerPoint bytes into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(byte[] bytes, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(bytes, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Converts a PowerPoint stream into C# source code and saves it to <paramref name="outputCsPath"/>.</summary>
    public static DocumentCSharpExportResult SaveAsCSharp(Stream stream, string outputCsPath, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);
        DocumentCSharpExportResult result = ConvertToCSharp(stream, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>Applies an <see cref="OoxmlTheme"/> to a PowerPoint presentation or slide file and saves it to <paramref name="outputPath"/>.</summary>
    public static void ApplyThemeToFile(string inputPath, string outputPath, OoxmlTheme theme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(theme);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(inputPath);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(outputPath);

        TemplatePackage pkg = TemplatePackage.Open(inputPath, string.Empty);
        if (pkg.XmlParts.ContainsKey("ppt/presentation.xml"))
        {
            PresentationThemeApplier.ApplyToPresentation(pkg, theme);
            PresentationThemeApplier.SavePresentationPackage(pkg, outputPath);
            return;
        }

        if (SingleSlidePackageCodec.FindSldxSlidePart(pkg.XmlParts) is not null)
        {
            byte[] pptxBytes = SingleSlidePackageCodec.ConvertSldxToPptx(File.ReadAllBytes(inputPath));
            TemplatePackage deckPkg = TemplatePackage.Open(pptxBytes, "ppt/presentation.xml");
            PresentationThemeApplier.ApplyToPresentation(deckPkg, theme);
            PresentationThemeApplier.SavePresentationPackage(deckPkg, outputPath);
            return;
        }

        throw new NotSupportedException($"Unsupported PresentationML file for theme application: '{inputPath}'.");
    }

    /// <summary>Applies a named theme preset or theme file path to a PowerPoint file and saves it to <paramref name="outputPath"/>.</summary>
    public static void ApplyThemeToFile(string inputPath, string outputPath, string themePresetOrPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themePresetOrPath);
        ApplyThemeToFile(inputPath, outputPath, OoxmlThemeApplierShared.ResolveTheme(themePresetOrPath));
    }

    private static TemplatePackage OpenValidatedPresentationPackage(byte[] packageBytes, string targetLabel)
    {
        TemplatePackage pkg = TemplatePackage.Open(packageBytes, "[Content_Types].xml");
        if (OoxmlFormatCatalog.HasMacroParts(
                pkg.XmlParts.Keys.Concat(pkg.BinaryParts.Keys),
                pkg.XmlParts.GetValueOrDefault("[Content_Types].xml")))
        {
            throw new NotSupportedException($"Macro-enabled OOXML packages cannot be exported to {targetLabel}.");
        }

        OoxmlDocumentKind kind = OoxmlPackageValidator.DetectDocumentKind(pkg.XmlParts);
        if (kind == OoxmlDocumentKind.PresentationSlide)
        {
            byte[] wrappedPptx = SingleSlidePackageCodec.ConvertSldxToPptx(packageBytes);
            return TemplatePackage.Open(wrappedPptx, "[Content_Types].xml");
        }

        if (kind != OoxmlDocumentKind.Presentation)
        {
            throw new NotSupportedException($"Expected a PresentationML package for {targetLabel} export, but detected '{kind}'.");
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
