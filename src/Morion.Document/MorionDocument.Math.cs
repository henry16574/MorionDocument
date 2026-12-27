using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Morion.Document.Equations;
using Morion.Document.Pdf;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Parses a LaTeX math string into a structured NativeAOT <see cref="MathRowNode"/> syntax tree.</summary>
    public static MathRowNode ParseLatex(string? latex) => MathLatexParser.Parse(latex);

    /// <summary>Converts a LaTeX math string directly into an ECMA-376 <c>&lt;m:oMathPara&gt;</c> or <c>&lt;m:oMath&gt;</c> XML element.</summary>
    public static XElement LatexToOmml(
        string latex,
        MathDisplayMode mode = MathDisplayMode.Display,
        MathEquationOptions? options = null) =>
        OmmlXmlCodec.ParseLatexToOmmlDirect(latex, mode, options);

    /// <summary>Decodes an ECMA-376 <c>&lt;m:oMathPara&gt;</c>, <c>&lt;m:oMath&gt;</c>, or <c>&lt;a14:m&gt;</c> XML element back into canonical LaTeX.</summary>
    public static string OmmlToLatex(XElement? omml) =>
        MathAstSerializer.ToLatex(OmmlXmlCodec.FromOmmlElement(omml));

    /// <summary>Converts a LaTeX math string into readable linear Unicode notation.</summary>
    public static string LatexToUnicodeLinear(string? latex) =>
        MathAstSerializer.ToUnicodeLinear(MathLatexParser.Parse(latex));

    /// <summary>Returns the 12 built-in classic Office mathematical equation presets.</summary>
    public static IReadOnlyList<MathEquationPreset> GetMathPresets() => MathLatexCatalog.Presets;

    /// <summary>Returns structural mathematical snippets across all 9 Office categories.</summary>
    public static IReadOnlyList<MathTemplateSnippet> GetMathTemplates() => MathLatexCatalog.StructureTemplates;

    /// <summary>Returns quick mathematical symbols across all 4 Office symbol palette categories.</summary>
    public static IReadOnlyList<MathSymbolEntry> GetMathSymbols() => MathLatexCatalog.Symbols;

    /// <summary>
    /// Losslessly renders 2D vector mathematical equations onto an existing PDF 1.4–2.0 document
    /// via isolated Form XObjects while embedding round-trip metadata markers.
    /// </summary>
    public static byte[] ApplyPdfEquations(
        byte[] pdfBytes,
        IReadOnlyList<PdfEquationAnnotation> equations,
        PdfAnnotationOptions? options = null) =>
        PdfEquationOverlayWriter.Apply(pdfBytes, equations, options);

    /// <summary>
    /// Reads <paramref name="inputPath"/>, losslessly renders 2D vector mathematical equations,
    /// and writes the updated PDF document to <paramref name="outputPath"/>.
    /// </summary>
    public static void ApplyPdfEquations(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfEquationAnnotation> equations,
        PdfAnnotationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(equations);
        byte[] updated = PdfEquationOverlayWriter.Apply(File.ReadAllBytes(inputPath), equations, options);
        WriteBytesEnsuringDirectory(outputPath, updated);
    }

    /// <summary>
    /// Asynchronously renders 2D vector mathematical equations onto an in-memory PDF 1.4–2.0 document.
    /// </summary>
    public static Task<byte[]> ApplyPdfEquationsAsync(
        byte[] pdfBytes,
        IReadOnlyList<PdfEquationAnnotation> equations,
        PdfAnnotationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(equations);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<byte[]>(cancellationToken)
            : Task.FromResult(PdfEquationOverlayWriter.Apply(pdfBytes, equations, options));
    }

    /// <summary>
    /// Asynchronously reads <paramref name="inputPath"/>, renders 2D vector mathematical equations,
    /// and writes the updated PDF document to <paramref name="outputPath"/>.
    /// </summary>
    public static async Task ApplyPdfEquationsAsync(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfEquationAnnotation> equations,
        PdfAnnotationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(equations);
        cancellationToken.ThrowIfCancellationRequested();

        byte[] pdfBytes = await File.ReadAllBytesAsync(inputPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] updated = PdfEquationOverlayWriter.Apply(pdfBytes, equations, options);
        await WriteFileBytesAsync(outputPath, updated, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Extracts persisted <see cref="PdfEquationAnnotation"/> round-trip metadata from a PDF byte payload.</summary>
    public static IReadOnlyList<PdfEquationAnnotation> ExtractPdfEquationMetadata(
        byte[] pdfBytes,
        PdfReadOptions? readOptions = null) =>
        PdfEquationOverlayWriter.ExtractMetadata(pdfBytes, readOptions);
}
