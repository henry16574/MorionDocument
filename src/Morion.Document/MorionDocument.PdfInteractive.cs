using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Permanently applies true content-stripping PDF redactions onto an existing PDF 1.4–2.0 document.</summary>
    public static byte[] ApplyPdfRedactions(byte[] pdfBytes, IReadOnlyList<PdfRedactionBox> redactions, PdfRedactionOptions? options = null) =>
        MorionPdf.ApplyRedactions(pdfBytes, redactions, options);

    /// <summary>Reads <paramref name="inputPath"/>, permanently applies true content-stripping PDF redactions, and writes to <paramref name="outputPath"/>.</summary>
    public static void ApplyPdfRedactions(string inputPath, string outputPath, IReadOnlyList<PdfRedactionBox> redactions, PdfRedactionOptions? options = null) =>
        MorionPdf.ApplyRedactions(inputPath, outputPath, redactions, options);

    /// <summary>Asynchronously applies true content-stripping PDF redactions onto an in-memory PDF 1.4–2.0 document.</summary>
    public static Task<byte[]> ApplyPdfRedactionsAsync(
        byte[] pdfBytes, IReadOnlyList<PdfRedactionBox> redactions, PdfRedactionOptions? options = null, CancellationToken cancellationToken = default) =>
        MorionPdf.ApplyRedactionsAsync(pdfBytes, redactions, options, cancellationToken);

    /// <summary>Asynchronously applies true content-stripping PDF redactions from <paramref name="inputPath"/> and writes to <paramref name="outputPath"/>.</summary>
    public static Task ApplyPdfRedactionsAsync(
        string inputPath, string outputPath, IReadOnlyList<PdfRedactionBox> redactions, PdfRedactionOptions? options = null, CancellationToken cancellationToken = default) =>
        MorionPdf.ApplyRedactionsAsync(inputPath, outputPath, redactions, options, cancellationToken);

    /// <summary>Losslessly renders vector freehand ink strokes and/or rotated translucent rubber stamps onto an existing PDF.</summary>
    public static byte[] ApplyPdfAnnotations(
        byte[] pdfBytes, IReadOnlyList<PdfInkStroke>? inkStrokes, IReadOnlyList<PdfStampAnnotation>? stamps, PdfAnnotationOptions? options = null) =>
        MorionPdf.ApplyAnnotations(pdfBytes, inkStrokes, stamps, options);

    /// <summary>Reads <paramref name="inputPath"/>, applies vector ink strokes and/or stamp annotations, and writes to <paramref name="outputPath"/>.</summary>
    public static void ApplyPdfAnnotations(
        string inputPath, string outputPath, IReadOnlyList<PdfInkStroke>? inkStrokes, IReadOnlyList<PdfStampAnnotation>? stamps, PdfAnnotationOptions? options = null) =>
        MorionPdf.ApplyAnnotations(inputPath, outputPath, inkStrokes, stamps, options);

    /// <summary>Asynchronously applies vector freehand ink strokes and/or rotated translucent stamp annotations.</summary>
    public static Task<byte[]> ApplyPdfAnnotationsAsync(
        byte[] pdfBytes, IReadOnlyList<PdfInkStroke>? inkStrokes, IReadOnlyList<PdfStampAnnotation>? stamps,
        PdfAnnotationOptions? options = null, CancellationToken cancellationToken = default) =>
        MorionPdf.ApplyAnnotationsAsync(pdfBytes, inkStrokes, stamps, options, cancellationToken);

    /// <summary>Asynchronously applies vector ink strokes and/or stamp annotations from <paramref name="inputPath"/> to <paramref name="outputPath"/>.</summary>
    public static Task ApplyPdfAnnotationsAsync(
        string inputPath, string outputPath, IReadOnlyList<PdfInkStroke>? inkStrokes, IReadOnlyList<PdfStampAnnotation>? stamps,
        PdfAnnotationOptions? options = null, CancellationToken cancellationToken = default) =>
        MorionPdf.ApplyAnnotationsAsync(inputPath, outputPath, inkStrokes, stamps, options, cancellationToken);
}
