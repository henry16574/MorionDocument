using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Morion.Document.Templates;

namespace Morion.Document.Export;

/// <summary>
/// Exports Word (<c>.docx</c>), PowerPoint (<c>.pptx</c>), and Excel (<c>.xlsx</c>) packages to responsive Fluent 2 HTML5 documents.
/// </summary>
public static class OoxmlHtmlExporter
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Performs the convert to html operation.</summary>
    public static string ConvertToHtml(string path, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        using FileStream fs = File.OpenRead(path);
        return ConvertToHtml(fs, options);
    }

    /// <summary>Performs the convert to html operation.</summary>
    public static string ConvertToHtml(byte[] bytes, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        using var ms = new MemoryStream(bytes, writable: false);
        return ConvertToHtml(ms, options);
    }

    /// <summary>Performs the convert to html operation.</summary>
    public static string ConvertToHtml(Stream stream, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= new OoxmlHtmlExportOptions();

        byte[] rawBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(FlatOpcXmlConverter.ReadStreamBytes(stream));
        TemplatePackage pkg = TemplatePackage.Open(rawBytes, "[Content_Types].xml");
        if (OoxmlFormatCatalog.HasMacroParts(
                pkg.XmlParts.Keys.Concat(pkg.BinaryParts.Keys),
                pkg.XmlParts.GetValueOrDefault("[Content_Types].xml")))
        {
            throw new NotSupportedException("Macro-enabled OOXML packages cannot be exported to HTML.");
        }

        OoxmlDocumentKind kind = OoxmlPackageValidator.DetectDocumentKind(pkg.XmlParts);
        if (kind == OoxmlDocumentKind.PresentationSlide)
        {
            byte[] wrappedPptx = Presentation.SingleSlidePackageCodec.ConvertSldxToPptx(rawBytes);
            pkg = TemplatePackage.Open(wrappedPptx, "[Content_Types].xml");
            kind = OoxmlDocumentKind.Presentation;
        }

        return kind switch
        {
            OoxmlDocumentKind.Word => WordHtmlConverter.Convert(pkg, options),
            OoxmlDocumentKind.Presentation => PresentationHtmlConverter.Convert(pkg, options),
            OoxmlDocumentKind.Spreadsheet => SpreadsheetHtmlConverter.Convert(pkg, options),
            _ => throw new InvalidDataException("Unsupported or unrecognized OOXML package kind for HTML export.")
        };
    }

    /// <summary>Performs the save as html operation.</summary>
    public static void SaveAsHtml(string inputPath, string outputHtmlPath, OoxmlHtmlExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputHtmlPath);

        string html = ConvertToHtml(inputPath, options);
        string fullOutput = Path.GetFullPath(outputHtmlPath);
        string? dir = Path.GetDirectoryName(fullOutput);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(fullOutput, html, Utf8NoBom);
    }
}
