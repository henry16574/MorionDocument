using System;
using System.Collections.Generic;
using System.IO;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Merges multiple PDF 1.4–2.0 binary documents in order into a single standalone PDF document.</summary>
    public static byte[] MergePdf(IEnumerable<byte[]> pdfDocuments, PdfMergeOptions? options = null) =>
        MorionPdf.Merge(pdfDocuments, options);

    /// <summary>Merges the supplied PDF binary documents in order into a single standalone PDF document.</summary>
    public static byte[] MergePdf(params ReadOnlySpan<byte[]> pdfDocuments) =>
        MorionPdf.Merge(pdfDocuments);

    /// <summary>Merges multiple PDF files from disk in order into a single standalone PDF byte array.</summary>
    public static byte[] MergePdf(IEnumerable<string> inputPaths, PdfMergeOptions? options = null) =>
        MorionPdf.Merge(inputPaths, options);

    /// <summary>Merges multiple PDF files from disk and writes the merged PDF to <paramref name="outputPdfPath"/>.</summary>
    public static void MergePdfToFile(IEnumerable<string> inputPaths, string outputPdfPath, PdfMergeOptions? options = null) =>
        MorionPdf.MergeToFile(inputPaths, outputPdfPath, options);

    /// <summary>Splits a PDF document into individual single-page standalone PDF documents.</summary>
    public static IReadOnlyList<byte[]> SplitPdf(byte[] pdfBytes, PdfReadOptions? readOptions = null) =>
        MorionPdf.Split(pdfBytes, readOptions);

    /// <summary>Splits a PDF document into standalone PDF chunks of at most <paramref name="pagesPerChunk"/> pages each.</summary>
    public static IReadOnlyList<byte[]> SplitPdf(byte[] pdfBytes, int pagesPerChunk, PdfReadOptions? readOptions = null) =>
        MorionPdf.Split(pdfBytes, pagesPerChunk, readOptions);

    /// <summary>Splits a PDF file from disk into individual single-page standalone PDF documents.</summary>
    public static IReadOnlyList<byte[]> SplitPdf(string inputPdfPath, PdfReadOptions? readOptions = null) =>
        MorionPdf.Split(inputPdfPath, readOptions);

    /// <summary>Extracts the specified 1-based pages (preserving caller-specified order) into a new standalone PDF document.</summary>
    public static byte[] ExtractPdfPages(byte[] pdfBytes, IEnumerable<int> pageNumbers1Based, PdfReadOptions? readOptions = null) =>
        MorionPdf.ExtractPages(pdfBytes, pageNumbers1Based, readOptions);

    /// <summary>Extracts the specified 1-based pages (preserving caller-specified order) into a new standalone PDF document.</summary>
    public static byte[] ExtractPdfPages(byte[] pdfBytes, params ReadOnlySpan<int> pageNumbers1Based) =>
        MorionPdf.ExtractPages(pdfBytes, pageNumbers1Based);

    /// <summary>Extracts the specified 1-based pages from a PDF file on disk into a new standalone PDF byte array.</summary>
    public static byte[] ExtractPdfPages(string inputPdfPath, IEnumerable<int> pageNumbers1Based, PdfReadOptions? readOptions = null) =>
        MorionPdf.ExtractPages(inputPdfPath, pageNumbers1Based, readOptions);

    /// <summary>Rotates all pages (when <paramref name="pageNumbers1Based"/> is <see langword="null"/> or empty) or only the specified 1-based pages by a multiple of 90 degrees clockwise.</summary>
    public static byte[] RotatePdfPages(byte[] pdfBytes, int rotationDegrees, IEnumerable<int>? pageNumbers1Based = null, PdfReadOptions? readOptions = null) =>
        MorionPdf.RotatePages(pdfBytes, rotationDegrees, pageNumbers1Based, readOptions);

    /// <summary>Rotates the specified 1-based pages (or all pages when empty) by a multiple of 90 degrees clockwise.</summary>
    public static byte[] RotatePdfPages(byte[] pdfBytes, int rotationDegrees, params ReadOnlySpan<int> pageNumbers1Based) =>
        MorionPdf.RotatePages(pdfBytes, rotationDegrees, pageNumbers1Based);

    /// <summary>Rotates pages of a PDF file from disk and returns the updated PDF bytes.</summary>
    public static byte[] RotatePdfPages(string inputPdfPath, int rotationDegrees, IEnumerable<int>? pageNumbers1Based = null, PdfReadOptions? readOptions = null) =>
        MorionPdf.RotatePages(inputPdfPath, rotationDegrees, pageNumbers1Based, readOptions);

    /// <summary>Stamps an image (with optional pure-managed blending effects, rotation, and flip) onto the specified 1-based page.</summary>
    public static byte[] StampPdfImage(
        byte[] pdfBytes, byte[] imageBytes, int page1Based, double xPt, double yPt, double maxWidthPt, double maxHeightPt,
        DocumentImageEffectOptions? effects = null, PdfReadOptions? readOptions = null, double rotationDegrees = 0.0, bool flipHorizontal = false, bool flipVertical = false) =>
        MorionPdf.StampImage(pdfBytes, imageBytes, page1Based, xPt, yPt, maxWidthPt, maxHeightPt, effects, readOptions, rotationDegrees, flipHorizontal, flipVertical);

    /// <summary>Losslessly applies normalized-coordinate text override patches onto an existing PDF document.</summary>
    public static byte[] ApplyPdfTextPatches(byte[] pdfBytes, IReadOnlyList<PdfTextPatch> patches, PdfTextPatchOptions? options = null) =>
        MorionPdf.ApplyTextPatches(pdfBytes, patches, options);

    /// <summary>Reads <paramref name="inputPath"/>, applies text override patches, and writes the updated PDF to <paramref name="outputPath"/>.</summary>
    public static void ApplyPdfTextPatches(string inputPath, string outputPath, IReadOnlyList<PdfTextPatch> patches, PdfTextPatchOptions? options = null) =>
        MorionPdf.ApplyTextPatches(inputPath, outputPath, patches, options);

    /// <summary>Prepares a lossless incremental-update detached PKCS#7 / PAdES signature via callback.</summary>
    public static byte[] PrepareAndSignPdf(byte[] pdfBytes, PdfDigitalSignatureOptions options, Func<byte[], byte[]> signHashOrContentCallback) =>
        MorionPdf.PrepareAndSign(pdfBytes, options, signHashOrContentCallback);

    /// <summary>Reads <paramref name="inputPdfPath"/>, signs it via callback, and writes the signed PDF to <paramref name="outputPdfPath"/>.</summary>
    public static void PrepareAndSignPdfToFile(string inputPdfPath, string outputPdfPath, PdfDigitalSignatureOptions options, Func<byte[], byte[]> signHashOrContentCallback) =>
        MorionPdf.PrepareAndSignToFile(inputPdfPath, outputPdfPath, options, signHashOrContentCallback);

    /// <summary>Reads all digital signature dictionaries (<c>/Type /Sig</c>) from a signed PDF.</summary>
    public static IReadOnlyList<PdfDigitalSignatureInfo> ReadPdfSignatures(byte[] signedPdfBytes, PdfReadOptions? readOptions = null) =>
        MorionPdf.ReadSignatures(signedPdfBytes, readOptions);

    /// <summary>Stamps pages from <paramref name="overlayPdfBytes"/> on top of <paramref name="targetPdfBytes"/> as scalable vector Form XObjects.</summary>
    public static byte[] OverlayPdf(
        byte[] targetPdfBytes, byte[] overlayPdfBytes, PdfPageLayerOptions? options = null, PdfReadOptions? targetReadOptions = null, PdfReadOptions? overlayReadOptions = null) =>
        MorionPdf.Overlay(targetPdfBytes, overlayPdfBytes, options, targetReadOptions, overlayReadOptions);

    /// <summary>Stamps pages from <paramref name="underlayPdfBytes"/> beneath <paramref name="targetPdfBytes"/> page contents.</summary>
    public static byte[] UnderlayPdf(
        byte[] targetPdfBytes, byte[] underlayPdfBytes, PdfPageLayerOptions? options = null, PdfReadOptions? targetReadOptions = null, PdfReadOptions? underlayReadOptions = null) =>
        MorionPdf.Underlay(targetPdfBytes, underlayPdfBytes, options, targetReadOptions, underlayReadOptions);

    /// <summary>Renders a composable <see cref="PdfLayoutContainer"/> directly onto a specific page rectangle of an existing PDF.</summary>
    public static byte[] StampPdfContainer(
        byte[] pdfBytes, int pageNumber1Based, PdfRect rectTopDownPt, Action<PdfLayoutContainer> configure, PdfReadOptions? readOptions = null) =>
        MorionPdf.StampContainer(pdfBytes, pageNumber1Based, rectTopDownPt, configure, readOptions);

    /// <summary>Embeds file attachments into an existing PDF document (<c>/Names /EmbeddedFiles</c> and <c>/AF</c>).</summary>
    public static byte[] AttachFilesToPdf(byte[] pdfBytes, IReadOnlyList<PdfFileAttachment> attachments, PdfReadOptions? readOptions = null) =>
        MorionPdf.AttachFiles(pdfBytes, attachments, readOptions);

    /// <summary>Reads all embedded file attachments (<c>/Names /EmbeddedFiles</c> and <c>/AF</c>) from a PDF document.</summary>
    public static IReadOnlyList<PdfFileAttachment> ReadPdfAttachments(byte[] pdfBytes, PdfReadOptions? readOptions = null) =>
        MorionPdf.ReadAttachments(pdfBytes, readOptions);

    private static void WriteBytesEnsuringDirectory(string outputPath, byte[] bytes)
    {
        string full = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(full, bytes);
    }
}
