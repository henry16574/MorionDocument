using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf.Rendering;
using Morion.Document.Pdf.Signatures;

namespace Morion.Document.Pdf;

public static partial class MorionPdf
{
    /// <summary>Audits an in-memory PDF document against the requested PDF/A or PDF/UA-1 conformance profile.</summary>
    public static PdfConformanceAuditReport AuditConformance(byte[] pdfBytes, PdfConformanceProfile profile) =>
        PdfConformanceAuditor.Audit(pdfBytes, profile);

    /// <summary>Audits a PDF file on disk against the requested PDF/A or PDF/UA-1 conformance profile.</summary>
    public static PdfConformanceAuditReport AuditConformance(string pdfPath, PdfConformanceProfile profile) =>
        PdfConformanceAuditor.Audit(pdfPath, profile);

    /// <summary>Asynchronously audits a PDF file on disk against the requested conformance profile.</summary>
    public static async Task<PdfConformanceAuditReport> AuditConformanceAsync(
        string pdfPath, PdfConformanceProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = await File.ReadAllBytesAsync(pdfPath, cancellationToken).ConfigureAwait(false);
        return PdfConformanceAuditor.Audit(bytes, profile);
    }

    /// <summary>Inspects Tagged PDF logical structure nodes beneath catalog <c>/StructTreeRoot</c>.</summary>
    public static IReadOnlyList<PdfStructureElementInfo> ReadStructureTree(byte[] pdfBytes, int maxNodes = 64) =>
        PdfConformanceAuditor.ReadStructureTree(pdfBytes, maxNodes);

    /// <summary>Reads Optional Content Groups (OCG layers) defined in an in-memory PDF document.</summary>
    public static IReadOnlyList<PdfOptionalLayerInfo> ReadOptionalLayers(byte[] pdfBytes) =>
        PdfOptionalContentOperations.ReadLayers(pdfBytes);

    /// <summary>Reads Optional Content Groups (OCG layers) defined in a PDF file on disk.</summary>
    public static IReadOnlyList<PdfOptionalLayerInfo> ReadOptionalLayers(string pdfPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        return PdfOptionalContentOperations.ReadLayers(File.ReadAllBytes(pdfPath));
    }

    /// <summary>Asynchronously reads Optional Content Groups (OCG layers) defined in a PDF file on disk.</summary>
    public static async Task<IReadOnlyList<PdfOptionalLayerInfo>> ReadOptionalLayersAsync(
        string pdfPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = await File.ReadAllBytesAsync(pdfPath, cancellationToken).ConfigureAwait(false);
        return PdfOptionalContentOperations.ReadLayers(bytes);
    }

    /// <summary>Updates default visibility of named Optional Content Groups (OCG layers).</summary>
    public static byte[] SetOptionalLayerVisibility(
        byte[] pdfBytes, IReadOnlyDictionary<string, bool> visibilityByLayerName) =>
        PdfOptionalContentOperations.SetLayerVisibility(pdfBytes, visibilityByLayerName);

    /// <summary>Updates default visibility of named OCG layers in a PDF file on disk.</summary>
    public static void SetOptionalLayerVisibility(
        string inputPdfPath, string outputPdfPath, IReadOnlyDictionary<string, bool> visibilityByLayerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, PdfOptionalContentOperations.SetLayerVisibility(File.ReadAllBytes(inputPdfPath), visibilityByLayerName));
    }

    /// <summary>Asynchronously updates default visibility of named OCG layers in a PDF file on disk.</summary>
    public static async Task SetOptionalLayerVisibilityAsync(
        string inputPdfPath, string outputPdfPath, IReadOnlyDictionary<string, bool> visibilityByLayerName, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] src = await File.ReadAllBytesAsync(inputPdfPath, cancellationToken).ConfigureAwait(false);
        byte[] updated = PdfOptionalContentOperations.SetLayerVisibility(src, visibilityByLayerName);
        await WriteFileBytesAsync(outputPdfPath, updated, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Prepares a detached PKCS#7 / PAdES signature using the caller-provided signing callback.</summary>
    public static byte[] PrepareAndSign(
        byte[] pdfBytes, PdfDigitalSignatureOptions options, Func<byte[], byte[]> signHashOrContentCallback) =>
        PdfSignaturePipeline.PrepareAndSign(pdfBytes, options, signHashOrContentCallback);

    /// <summary>Reads <paramref name="inputPdfPath"/>, signs it via callback, and saves the signed PDF to <paramref name="outputPdfPath"/>.</summary>
    public static void PrepareAndSignToFile(
        string inputPdfPath, string outputPdfPath, PdfDigitalSignatureOptions options, Func<byte[], byte[]> signHashOrContentCallback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, PdfSignaturePipeline.PrepareAndSign(File.ReadAllBytes(inputPdfPath), options, signHashOrContentCallback));
    }

    /// <summary>Reads all digital signature dictionaries (<c>/Type /Sig</c>) from a signed PDF.</summary>
    public static IReadOnlyList<PdfDigitalSignatureInfo> ReadSignatures(byte[] signedPdfBytes, PdfReadOptions? readOptions = null) =>
        PdfSignaturePipeline.ReadSignatures(signedPdfBytes, readOptions);

    /// <summary>Signs an existing PDF document using an X.509 certificate's RSA or ECDSA private key.</summary>
    public static byte[] SignWithCertificate(
        byte[] pdfBytes, X509Certificate2 certificate, PdfCertificateSignOptions? options = null) =>
        PdfSignatureVerifier.SignWithCertificate(pdfBytes, certificate, options);

    /// <summary>Reads <paramref name="inputPdfPath"/>, signs it with <paramref name="certificate"/>, and writes to <paramref name="outputPdfPath"/>.</summary>
    public static void SignWithCertificateToFile(
        string inputPdfPath, string outputPdfPath, X509Certificate2 certificate, PdfCertificateSignOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, PdfSignatureVerifier.SignWithCertificate(File.ReadAllBytes(inputPdfPath), certificate, options));
    }

    /// <summary>Asynchronously signs an in-memory PDF document using an X.509 certificate.</summary>
    public static Task<byte[]> SignWithCertificateAsync(
        byte[] pdfBytes, X509Certificate2 certificate, PdfCertificateSignOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(certificate);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<byte[]>(cancellationToken)
            : Task.FromResult(PdfSignatureVerifier.SignWithCertificate(pdfBytes, certificate, options));
    }

    /// <summary>Asynchronously signs a PDF file on disk using an X.509 certificate.</summary>
    public static async Task SignWithCertificateToFileAsync(
        string inputPdfPath, string outputPdfPath, X509Certificate2 certificate, PdfCertificateSignOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        ArgumentNullException.ThrowIfNull(certificate);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] src = await File.ReadAllBytesAsync(inputPdfPath, cancellationToken).ConfigureAwait(false);
        byte[] signed = PdfSignatureVerifier.SignWithCertificate(src, certificate, options);
        await WriteFileBytesAsync(outputPdfPath, signed, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cryptographically verifies all digital signatures and RFC 3161 document timestamps in an in-memory PDF.</summary>
    public static PdfDocumentSignatureVerificationReport VerifySignatures(
        byte[] pdfBytes, PdfSignatureVerificationOptions? options = null) =>
        PdfSignatureVerifier.Verify(pdfBytes, options);

    /// <summary>Cryptographically verifies all digital signatures and document timestamps in a PDF file on disk.</summary>
    public static PdfDocumentSignatureVerificationReport VerifySignatures(
        string pdfPath, PdfSignatureVerificationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        return PdfSignatureVerifier.Verify(File.ReadAllBytes(pdfPath), options);
    }

    /// <summary>Asynchronously verifies all digital signatures in an in-memory PDF document.</summary>
    public static Task<PdfDocumentSignatureVerificationReport> VerifySignaturesAsync(
        byte[] pdfBytes, PdfSignatureVerificationOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        return cancellationToken.IsCancellationRequested
            ? Task.FromCanceled<PdfDocumentSignatureVerificationReport>(cancellationToken)
            : Task.FromResult(PdfSignatureVerifier.Verify(pdfBytes, options));
    }

    /// <summary>Asynchronously verifies all digital signatures in a PDF file on disk.</summary>
    public static async Task<PdfDocumentSignatureVerificationReport> VerifySignaturesAsync(
        string pdfPath, PdfSignatureVerificationOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = await File.ReadAllBytesAsync(pdfPath, cancellationToken).ConfigureAwait(false);
        return PdfSignatureVerifier.Verify(bytes, options);
    }

    /// <summary>Appends PAdES Long-Term Validation (<c>/DSS</c> and <c>/VRI</c>) materials via an incremental update.</summary>
    public static byte[] AppendLtvValidationData(byte[] pdfBytes, PdfLtvValidationData validationData) =>
        PdfLtvSignatureWriter.AppendDss(pdfBytes, validationData);

    /// <summary>Appends PAdES LTV validation materials to a PDF file on disk.</summary>
    public static void AppendLtvValidationData(string inputPdfPath, string outputPdfPath, PdfLtvValidationData validationData)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, PdfLtvSignatureWriter.AppendDss(File.ReadAllBytes(inputPdfPath), validationData));
    }

    /// <summary>Asynchronously appends PAdES LTV validation materials to a PDF file on disk.</summary>
    public static async Task AppendLtvValidationDataAsync(
        string inputPdfPath, string outputPdfPath, PdfLtvValidationData validationData, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] src = await File.ReadAllBytesAsync(inputPdfPath, cancellationToken).ConfigureAwait(false);
        byte[] updated = PdfLtvSignatureWriter.AppendDss(src, validationData);
        await WriteFileBytesAsync(outputPdfPath, updated, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Appends an RFC 3161 PAdES <c>/DocTimeStamp</c> incremental signature update.</summary>
    public static byte[] AppendDocumentTimestamp(
        byte[] pdfBytes, PdfDocumentTimestampOptions options, Func<byte[], byte[]> tsaSignCallback) =>
        PdfLtvSignatureWriter.AppendDocumentTimestamp(pdfBytes, options, tsaSignCallback);

    /// <summary>Appends an RFC 3161 PAdES <c>/DocTimeStamp</c> incremental update to a PDF file on disk.</summary>
    public static void AppendDocumentTimestamp(
        string inputPdfPath, string outputPdfPath, PdfDocumentTimestampOptions options, Func<byte[], byte[]> tsaSignCallback)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        WriteBytesEnsuringDirectory(outputPdfPath, PdfLtvSignatureWriter.AppendDocumentTimestamp(File.ReadAllBytes(inputPdfPath), options, tsaSignCallback));
    }

    /// <summary>Asynchronously appends an RFC 3161 PAdES <c>/DocTimeStamp</c> update to a PDF file on disk.</summary>
    public static async Task AppendDocumentTimestampAsync(
        string inputPdfPath, string outputPdfPath, PdfDocumentTimestampOptions options, Func<byte[], byte[]> tsaSignCallback, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPdfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] src = await File.ReadAllBytesAsync(inputPdfPath, cancellationToken).ConfigureAwait(false);
        byte[] updated = PdfLtvSignatureWriter.AppendDocumentTimestamp(src, options, tsaSignCallback);
        await WriteFileBytesAsync(outputPdfPath, updated, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Inspects PAdES LTV (<c>/DSS</c>, <c>/VRI</c>, <c>/DocTimeStamp</c>) metadata in an in-memory PDF document.</summary>
    public static PdfLtvInspectionInfo InspectLtv(byte[] pdfBytes) =>
        PdfLtvSignatureWriter.InspectLtv(pdfBytes);

    /// <summary>Inspects PAdES LTV metadata in a PDF file on disk.</summary>
    public static PdfLtvInspectionInfo InspectLtv(string pdfPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        return PdfLtvSignatureWriter.InspectLtv(File.ReadAllBytes(pdfPath));
    }

    /// <summary>Asynchronously inspects PAdES LTV metadata in a PDF file on disk.</summary>
    public static async Task<PdfLtvInspectionInfo> InspectLtvAsync(string pdfPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pdfPath);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] bytes = await File.ReadAllBytesAsync(pdfPath, cancellationToken).ConfigureAwait(false);
        return PdfLtvSignatureWriter.InspectLtv(bytes);
    }

    /// <summary>Extracts top-down visual render scenes for specified (or all) PDF pages.</summary>
    public static IReadOnlyList<PdfPageRenderScene> ExtractPageRenderScenes(
        byte[] pdfBytes, IEnumerable<int>? pageNumbers1Based = null, PdfReadOptions? readOptions = null) =>
        PdfRasterizationPipeline.ExtractScenes(pdfBytes, pageNumbers1Based, readOptions);

    /// <summary>Rasterizes PDF pages asynchronously using a pluggable <see cref="IPdfPageRasterizer"/>.</summary>
    public static Task<IReadOnlyList<PdfRasterizedPage>> RasterizePagesAsync(
        byte[] pdfBytes, IPdfPageRasterizer rasterizer, PdfRasterizationOptions? options = null, CancellationToken ct = default) =>
        PdfRasterizationPipeline.RasterizePagesAsync(pdfBytes, rasterizer, options, ct);

    /// <summary>Rasterizes a single 1-based PDF page asynchronously using a pluggable <see cref="IPdfPageRasterizer"/>.</summary>
    public static Task<PdfRasterizedPage> RasterizePageAsync(
        byte[] pdfBytes, int pageNumber1Based, IPdfPageRasterizer rasterizer, PdfRasterizationOptions? options = null, CancellationToken ct = default) =>
        PdfRasterizationPipeline.RasterizePageAsync(pdfBytes, pageNumber1Based, rasterizer, options, ct);

    /// <summary>Rasterizes PDF pages and writes them to <paramref name="outputDirectory"/>.</summary>
    public static Task<IReadOnlyList<string>> SavePagesAsImagesAsync(
        byte[] pdfBytes, string outputDirectory, IPdfPageRasterizer rasterizer, PdfRasterizationOptions? options = null, string fileNamePrefix = "page", CancellationToken ct = default) =>
        PdfRasterizationPipeline.SavePagesAsImagesAsync(pdfBytes, outputDirectory, rasterizer, options, fileNamePrefix, ct);
}
