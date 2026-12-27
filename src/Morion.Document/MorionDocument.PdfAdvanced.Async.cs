using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Asynchronously stamps <paramref name="overlayPdfBytes"/> on top of <paramref name="targetPdfBytes"/>.</summary>
    public static Task<byte[]> OverlayPdfAsync(
        byte[] targetPdfBytes, byte[] overlayPdfBytes, PdfPageLayerOptions? options = null,
        PdfReadOptions? targetReadOptions = null, PdfReadOptions? overlayReadOptions = null, CancellationToken cancellationToken = default) =>
        MorionPdf.OverlayAsync(targetPdfBytes, overlayPdfBytes, options, targetReadOptions, overlayReadOptions, cancellationToken);

    /// <summary>Asynchronously stamps <paramref name="underlayPdfBytes"/> beneath <paramref name="targetPdfBytes"/>.</summary>
    public static Task<byte[]> UnderlayPdfAsync(
        byte[] targetPdfBytes, byte[] underlayPdfBytes, PdfPageLayerOptions? options = null,
        PdfReadOptions? targetReadOptions = null, PdfReadOptions? underlayReadOptions = null, CancellationToken cancellationToken = default) =>
        MorionPdf.UnderlayAsync(targetPdfBytes, underlayPdfBytes, options, targetReadOptions, underlayReadOptions, cancellationToken);

    /// <summary>Asynchronously stamps a composable <see cref="PdfLayoutContainer"/> onto an existing PDF page.</summary>
    public static Task<byte[]> StampPdfContainerAsync(
        byte[] pdfBytes, int pageNumber1Based, PdfRect rectTopDownPt, Action<PdfLayoutContainer> configure,
        PdfReadOptions? readOptions = null, CancellationToken cancellationToken = default) =>
        MorionPdf.StampContainerAsync(pdfBytes, pageNumber1Based, rectTopDownPt, configure, readOptions, cancellationToken);

    /// <summary>Asynchronously embeds file attachments into a PDF document.</summary>
    public static Task<byte[]> AttachFilesToPdfAsync(
        byte[] pdfBytes, IReadOnlyList<PdfFileAttachment> attachments, PdfReadOptions? readOptions = null, CancellationToken cancellationToken = default) =>
        MorionPdf.AttachFilesAsync(pdfBytes, attachments, readOptions, cancellationToken);

    /// <summary>Asynchronously extracts all embedded file attachments from a PDF document.</summary>
    public static Task<IReadOnlyList<PdfFileAttachment>> ReadPdfAttachmentsAsync(
        byte[] pdfBytes, PdfReadOptions? readOptions = default, CancellationToken cancellationToken = default) =>
        MorionPdf.ReadAttachmentsAsync(pdfBytes, readOptions, cancellationToken);
}
