using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Equations;
using Morion.Document.Pdf.Ocr;
using Morion.Document.Pdf.Xfa;

namespace Morion.Document.Pdf;

public static partial class MorionPdf
{
    /// <summary>Applies normalized-coordinate text override patches onto an existing PDF document.</summary>
    public static byte[] ApplyTextPatches(
        byte[] pdfBytes,
        IReadOnlyList<PdfTextPatch> patches,
        PdfTextPatchOptions? options = null) =>
        PdfTextPatcher.Apply(pdfBytes, patches, options);

    /// <summary>Reads <paramref name="inputPath"/>, applies text override patches, and writes the result to <paramref name="outputPath"/>.</summary>
    public static void ApplyTextPatches(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfTextPatch> patches,
        PdfTextPatchOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(patches);
        WriteBytesEnsuringDirectory(outputPath, PdfTextPatcher.Apply(File.ReadAllBytes(inputPath), patches, options));
    }

    /// <summary>Asynchronously applies normalized-coordinate text override patches onto an in-memory PDF document.</summary>
    public static Task<byte[]> ApplyTextPatchesAsync(
        byte[] pdfBytes,
        IReadOnlyList<PdfTextPatch> patches,
        PdfTextPatchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(patches);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<byte[]>(cancellationToken)
            : Task.FromResult(PdfTextPatcher.Apply(pdfBytes, patches, options));
    }

    /// <summary>Asynchronously applies text override patches from <paramref name="inputPath"/> to <paramref name="outputPath"/>.</summary>
    public static async Task ApplyTextPatchesAsync(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfTextPatch> patches,
        PdfTextPatchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(patches);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] pdfBytes = await File.ReadAllBytesAsync(inputPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] patched = PdfTextPatcher.Apply(pdfBytes, patches, options);
        await WriteFileBytesAsync(outputPath, patched, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Permanently applies true content-stripping redactions onto an existing PDF document.</summary>
    public static byte[] ApplyRedactions(
        byte[] pdfBytes,
        IReadOnlyList<PdfRedactionBox> redactions,
        PdfRedactionOptions? options = null) =>
        PdfTextRedactor.Apply(pdfBytes, redactions, options);

    /// <summary>Reads <paramref name="inputPath"/>, applies content-stripping redactions, and writes the result to <paramref name="outputPath"/>.</summary>
    public static void ApplyRedactions(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfRedactionBox> redactions,
        PdfRedactionOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(redactions);
        WriteBytesEnsuringDirectory(outputPath, PdfTextRedactor.Apply(File.ReadAllBytes(inputPath), redactions, options));
    }

    /// <summary>Asynchronously applies true content-stripping redactions onto an in-memory PDF document.</summary>
    public static Task<byte[]> ApplyRedactionsAsync(
        byte[] pdfBytes,
        IReadOnlyList<PdfRedactionBox> redactions,
        PdfRedactionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(redactions);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<byte[]>(cancellationToken)
            : Task.FromResult(PdfTextRedactor.Apply(pdfBytes, redactions, options));
    }

    /// <summary>Asynchronously applies redactions from <paramref name="inputPath"/> and writes the output to <paramref name="outputPath"/>.</summary>
    public static async Task ApplyRedactionsAsync(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfRedactionBox> redactions,
        PdfRedactionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(redactions);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] pdfBytes = await File.ReadAllBytesAsync(inputPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] redacted = PdfTextRedactor.Apply(pdfBytes, redactions, options);
        await WriteFileBytesAsync(outputPath, redacted, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Losslessly applies vector ink strokes and/or translucent stamp annotations onto an existing PDF document.</summary>
    public static byte[] ApplyAnnotations(
        byte[] pdfBytes,
        IReadOnlyList<PdfInkStroke>? inkStrokes,
        IReadOnlyList<PdfStampAnnotation>? stamps,
        PdfAnnotationOptions? options = null) =>
        PdfAnnotationOverlayWriter.Apply(pdfBytes, inkStrokes, stamps, options);

    /// <summary>Reads <paramref name="inputPath"/>, applies ink/stamp annotations, and writes the output to <paramref name="outputPath"/>.</summary>
    public static void ApplyAnnotations(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfInkStroke>? inkStrokes,
        IReadOnlyList<PdfStampAnnotation>? stamps,
        PdfAnnotationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        WriteBytesEnsuringDirectory(outputPath, PdfAnnotationOverlayWriter.Apply(File.ReadAllBytes(inputPath), inkStrokes, stamps, options));
    }

    /// <summary>Asynchronously applies ink strokes and/or stamp annotations onto an in-memory PDF document.</summary>
    public static Task<byte[]> ApplyAnnotationsAsync(
        byte[] pdfBytes,
        IReadOnlyList<PdfInkStroke>? inkStrokes,
        IReadOnlyList<PdfStampAnnotation>? stamps,
        PdfAnnotationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<byte[]>(cancellationToken)
            : Task.FromResult(PdfAnnotationOverlayWriter.Apply(pdfBytes, inkStrokes, stamps, options));
    }

    /// <summary>Asynchronously applies ink/stamp annotations from <paramref name="inputPath"/> to <paramref name="outputPath"/>.</summary>
    public static async Task ApplyAnnotationsAsync(
        string inputPath,
        string outputPath,
        IReadOnlyList<PdfInkStroke>? inkStrokes,
        IReadOnlyList<PdfStampAnnotation>? stamps,
        PdfAnnotationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] pdfBytes = await File.ReadAllBytesAsync(inputPath, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] annotated = PdfAnnotationOverlayWriter.Apply(pdfBytes, inkStrokes, stamps, options);
        await WriteFileBytesAsync(outputPath, annotated, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Losslessly overlays 2D vector mathematical equations onto an existing PDF document.</summary>
    public static byte[] ApplyEquations(
        byte[] pdfBytes,
        IReadOnlyList<PdfEquationAnnotation>? equations,
        PdfAnnotationOptions? options = null) =>
        PdfEquationOverlayWriter.Apply(pdfBytes, equations, options);

    /// <summary>Asynchronously overlays 2D vector mathematical equations onto an in-memory PDF document.</summary>
    public static Task<byte[]> ApplyEquationsAsync(
        byte[] pdfBytes,
        IReadOnlyList<PdfEquationAnnotation>? equations,
        PdfAnnotationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<byte[]>(cancellationToken)
            : Task.FromResult(PdfEquationOverlayWriter.Apply(pdfBytes, equations, options));
    }

    /// <summary>Reads all interactive AcroForm field definitions from a PDF file on disk.</summary>
    public static IReadOnlyList<PdfFormFieldDefinition> ReadFormFields(string path, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(path, options);
        return PdfAcroFormParser.Parse(doc);
    }

    /// <summary>Reads all interactive AcroForm field definitions from an in-memory PDF document.</summary>
    public static IReadOnlyList<PdfFormFieldDefinition> ReadFormFields(byte[] bytes, PdfReadOptions? options = null) =>
        PdfAcroFormParser.Parse(bytes, options);

    /// <summary>Reads all interactive AcroForm field definitions from a PDF stream.</summary>
    public static IReadOnlyList<PdfFormFieldDefinition> ReadFormFields(Stream stream, PdfReadOptions? options = null)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(stream, options);
        return PdfAcroFormParser.Parse(doc);
    }

    /// <summary>Fills (and optionally flattens) AcroForm fields in a PDF file on disk.</summary>
    public static byte[] FillForm(string path, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null) =>
        PdfAcroFormFiller.Fill(path, fieldValues, options);

    /// <summary>Fills (and optionally flattens) AcroForm fields in an in-memory PDF document.</summary>
    public static byte[] FillForm(byte[] bytes, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null) =>
        PdfAcroFormFiller.Fill(bytes, fieldValues, options);

    /// <summary>Fills (and optionally flattens) AcroForm fields in a PDF stream.</summary>
    public static byte[] FillForm(Stream stream, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null) =>
        PdfAcroFormFiller.Fill(stream, fieldValues, options);

    /// <summary>Fills AcroForm fields in <paramref name="inputPath"/> and writes the result to <paramref name="outputPath"/>.</summary>
    public static void FillFormToFile(string inputPath, string outputPath, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null) =>
        PdfAcroFormFiller.FillToFile(inputPath, outputPath, fieldValues, options);

    /// <summary>Asynchronously fills AcroForm fields in a PDF file on disk.</summary>
    public static async Task<byte[]> FillFormAsync(
        string path, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(fieldValues);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] pdfBytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return PdfAcroFormFiller.Fill(pdfBytes, fieldValues, options);
    }

    /// <summary>Asynchronously fills AcroForm fields in an in-memory PDF document.</summary>
    public static Task<byte[]> FillFormAsync(
        byte[] bytes, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        ArgumentNullException.ThrowIfNull(fieldValues);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<byte[]>(cancellationToken)
            : Task.FromResult(PdfAcroFormFiller.Fill(bytes, fieldValues, options));
    }

    /// <summary>Asynchronously fills AcroForm fields in a PDF stream.</summary>
    public static async Task<byte[]> FillFormAsync(
        Stream stream, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(fieldValues);
        byte[] pdfBytes = await ReadStreamBytesAsync(stream, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return PdfAcroFormFiller.Fill(pdfBytes, fieldValues, options);
    }

    /// <summary>Asynchronously fills AcroForm fields in <paramref name="inputPath"/> and writes the output to <paramref name="outputPath"/>.</summary>
    public static async Task FillFormToFileAsync(
        string inputPath, string outputPath, IReadOnlyDictionary<string, string?> fieldValues, PdfFormFillOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(fieldValues);
        byte[] filledBytes = await FillFormAsync(inputPath, fieldValues, options, cancellationToken).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPath, filledBytes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Flattens interactive AcroForm fields in an in-memory PDF document into static page contents.</summary>
    public static byte[] FlattenForm(
        byte[] bytes,
        IReadOnlyDictionary<string, string?>? fieldValues = null,
        PdfFormFillOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        PdfFormFillOptions flatOpts = new(
            flatten: true,
            password: options?.Password,
            targetVersion: options?.TargetVersion,
            embeddedFontBytes: options?.EmbeddedFontBytes,
            autoDiscoverSystemFont: options?.AutoDiscoverSystemFont ?? true);
        return PdfAcroFormFiller.Fill(bytes, fieldValues ?? new Dictionary<string, string?>(), flatOpts);
    }

    /// <summary>Inspects embedded Adobe XFA form packages and field values with XXE protection.</summary>
    public static PdfXfaDocumentInfo InspectXfa(byte[] pdfBytes) =>
        PdfXfaProcessor.Inspect(pdfBytes);

    /// <summary>Asynchronously inspects embedded Adobe XFA form packages and field values.</summary>
    public static Task<PdfXfaDocumentInfo> InspectXfaAsync(byte[] pdfBytes, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(PdfXfaProcessor.Inspect(pdfBytes));
    }

    /// <summary>Updates XFA <c>datasets</c> XML values with XXE protection.</summary>
    public static byte[] FillXfa(byte[] pdfBytes, IReadOnlyDictionary<string, string> fieldValues) =>
        PdfXfaProcessor.FillDatasets(pdfBytes, fieldValues);

    /// <summary>Asynchronously updates XFA <c>datasets</c> XML values.</summary>
    public static Task<byte[]> FillXfaAsync(byte[] pdfBytes, IReadOnlyDictionary<string, string> fieldValues, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(PdfXfaProcessor.FillDatasets(pdfBytes, fieldValues));
    }

    /// <summary>Flattens an interactive XFA form into a pure static searchable PDF.</summary>
    public static byte[] FlattenXfa(byte[] pdfBytes, PdfXfaFlattenOptions? options = null) =>
        PdfXfaProcessor.FlattenToStaticPdf(pdfBytes, options);

    /// <summary>Asynchronously flattens an interactive XFA form into a pure static searchable PDF.</summary>
    public static Task<byte[]> FlattenXfaAsync(byte[] pdfBytes, PdfXfaFlattenOptions? options = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(PdfXfaProcessor.FlattenToStaticPdf(pdfBytes, options));
    }

    /// <summary>Runs OCR on scanned pages via <see cref="IPdfOcrEngine"/> and embeds an invisible searchable text layer.</summary>
    public static Task<byte[]> MakeSearchableAsync(
        byte[] pdfBytes, IPdfOcrEngine ocrEngine, PdfOcrSearchableOptions? options = null, CancellationToken ct = default) =>
        PdfSearchableLayerWriter.MakeSearchableAsync(pdfBytes, ocrEngine, options, ct);

    /// <summary>Runs OCR and writes the resulting searchable PDF to <paramref name="outputPath"/>.</summary>
    public static async Task MakeSearchableToFileAsync(
        byte[] pdfBytes, string outputPath, IPdfOcrEngine ocrEngine, PdfOcrSearchableOptions? options = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        byte[] output = await PdfSearchableLayerWriter.MakeSearchableAsync(pdfBytes, ocrEngine, options, ct).ConfigureAwait(false);
        await WriteFileBytesAsync(outputPath, output, ct).ConfigureAwait(false);
    }

    /// <summary>Extracts text natively where available and falls back to <see cref="IPdfOcrEngine"/> on scanned pages.</summary>
    public static Task<PdfOcrTextExtractionResult> ExtractTextWithOcrAsync(
        byte[] pdfBytes, IPdfOcrEngine ocrEngine, PdfOcrSearchableOptions? options = null, CancellationToken ct = default) =>
        PdfSearchableLayerWriter.ExtractTextWithOcrAsync(pdfBytes, ocrEngine, options, ct);
}
