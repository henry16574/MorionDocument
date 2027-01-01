using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Export;

/// <summary>
/// Pure managed, NativeAOT-compatible converter that transforms existing Word (<c>.docx</c>, <c>.dotx</c>, Flat OPC <c>.xml</c>),
/// Excel (<c>.xlsx</c>, <c>.xltx</c>), PowerPoint (<c>.pptx</c>, <c>.potx</c>, <c>.ppsx</c>, <c>.sldx</c>), and PDF (<c>.pdf</c>)
/// documents into clean, compilable <c>Morion.Document</c> fluent C# code.
/// </summary>
public static class DocumentCSharpExporter
{
    private static readonly byte[] PdfMagicPrefix = "%PDF-"u8.ToArray();

    /// <summary>
    /// Converts a document file on disk into fluent <c>Morion.Document</c> C# source code.
    /// </summary>
    public static DocumentCSharpExportResult ConvertToCSharp(string path, DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
        ValidateOptions(options);

        byte[] rawBytes = File.ReadAllBytes(path);
        return ConvertToCSharp(rawBytes, options);
    }

    /// <summary>
    /// Converts an in-memory document byte buffer (Word, Excel, PowerPoint, or PDF) into fluent <c>Morion.Document</c> C# source code.
    /// </summary>
    public static DocumentCSharpExportResult ConvertToCSharp(byte[] bytes, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length == 0)
        {
            throw new InvalidDataException("Source document payload cannot be empty.");
        }

        DocumentCSharpExportOptions effective = ValidateOptions(options);

        if (LooksLikePdf(bytes))
        {
            if (!MorionDocumentFeatureSwitches.EnablePdfCSharpExport)
            {
                throw new NotSupportedException("PDF C# export is disabled in this build.");
            }

            return PdfCSharpConverter.Convert(bytes, effective);
        }

        byte[] packageBytes = FlatOpcXmlConverter.UnwrapIfFlatOpc(bytes);
        TemplatePackage pkg = TemplatePackage.Open(packageBytes, "[Content_Types].xml", trackOriginalBytes: false);
        if (OoxmlFormatCatalog.HasMacroParts(pkg.BinaryParts.Keys, pkg.XmlParts.GetValueOrDefault("[Content_Types].xml")) ||
            OoxmlFormatCatalog.HasMacroParts(pkg.XmlParts.Keys, null))
        {
            throw new NotSupportedException("Macro-enabled OOXML packages cannot be converted to C# code.");
        }

        OoxmlDocumentKind kind = OoxmlPackageValidator.DetectDocumentKind(pkg.XmlParts);
        if (kind == OoxmlDocumentKind.PresentationSlide)
        {
            if (!MorionDocumentFeatureSwitches.EnablePresentation)
            {
                throw new NotSupportedException("Presentation C# export is disabled in this build.");
            }

            byte[] wrappedPptx = SingleSlidePackageCodec.ConvertSldxToPptx(packageBytes);
            pkg = TemplatePackage.Open(wrappedPptx, "[Content_Types].xml", trackOriginalBytes: false);
            kind = OoxmlDocumentKind.Presentation;
        }

        return kind switch
        {
            OoxmlDocumentKind.Word when MorionDocumentFeatureSwitches.EnableWord => WordCSharpConverter.Convert(pkg, effective),
            OoxmlDocumentKind.Spreadsheet when MorionDocumentFeatureSwitches.EnableSpreadsheet => SpreadsheetCSharpConverter.Convert(packageBytes, pkg, effective),
            OoxmlDocumentKind.Presentation when MorionDocumentFeatureSwitches.EnablePresentation => PresentationCSharpConverter.Convert(pkg, effective),
            OoxmlDocumentKind.Word or OoxmlDocumentKind.Spreadsheet or OoxmlDocumentKind.Presentation =>
                throw new NotSupportedException($"C# export for '{kind}' is disabled in this build."),
            _ => throw new InvalidDataException("Unsupported or unrecognized document format for C# export.")
        };
    }

    /// <summary>
    /// Converts a readable document stream (Word, Excel, PowerPoint, or PDF) into fluent <c>Morion.Document</c> C# source code.
    /// </summary>
    public static DocumentCSharpExportResult ConvertToCSharp(Stream stream, DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return ConvertToCSharp(FlatOpcXmlConverter.ReadStreamBytes(stream), options);
    }

    /// <summary>
    /// Converts <paramref name="inputPath"/> into C# source code, writes <paramref name="outputCsPath"/>
    /// (and companion image assets when using <see cref="DocumentCSharpImageMode.ExternalFileReference"/>),
    /// and returns the export result.
    /// </summary>
    public static DocumentCSharpExportResult SaveAsCSharp(
        string inputPath,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);

        DocumentCSharpExportResult result = ConvertToCSharp(inputPath, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>
    /// Converts in-memory document bytes into C# source code, writes <paramref name="outputCsPath"/>
    /// (and companion image assets when configured), and returns the export result.
    /// </summary>
    public static DocumentCSharpExportResult SaveAsCSharp(
        byte[] bytes,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);

        DocumentCSharpExportResult result = ConvertToCSharp(bytes, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    /// <summary>
    /// Converts a readable document stream into C# source code, writes <paramref name="outputCsPath"/>
    /// (and companion image assets when configured), and returns the export result.
    /// </summary>
    public static DocumentCSharpExportResult SaveAsCSharp(
        Stream stream,
        string outputCsPath,
        DocumentCSharpExportOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputCsPath);

        DocumentCSharpExportResult result = ConvertToCSharp(stream, options);
        result.WriteToFile(outputCsPath);
        return result;
    }

    private static DocumentCSharpExportOptions ValidateOptions(DocumentCSharpExportOptions? options)
    {
        DocumentCSharpExportOptions effective = options ?? new DocumentCSharpExportOptions();
        if (!effective.IsValidSemanticContract(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }
        return effective;
    }

    private static bool LooksLikePdf(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 4 &&
            bytes[0] == (byte)'P' && bytes[1] == (byte)'K' &&
            ((bytes[2] == 0x03 && bytes[3] == 0x04) || (bytes[2] == 0x05 && bytes[3] == 0x06)))
        {
            return false;
        }

        if (bytes.Length >= 4 &&
            ((bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == (byte)'<' && bytes[3] == 0x00) ||
             (bytes[0] == 0xFE && bytes[1] == 0xFF && bytes[2] == 0x00 && bytes[3] == (byte)'<')))
        {
            return false;
        }

        ReadOnlySpan<byte> trimmed = bytes;
        if (trimmed.Length >= 3 && trimmed[0] == 0xEF && trimmed[1] == 0xBB && trimmed[2] == 0xBF)
        {
            trimmed = trimmed[3..];
        }

        int i = 0;
        while (i < trimmed.Length && trimmed[i] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            i++;
        }

        if (i < trimmed.Length && trimmed[i] == (byte)'<')
        {
            return false;
        }

        int scanLen = Math.Min(bytes.Length, 1024);
        return bytes[..scanLen].IndexOf(PdfMagicPrefix) >= 0;
    }
}
