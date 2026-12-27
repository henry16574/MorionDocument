using System;
using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Signatures;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Asynchronously audits a PDF file on disk against the requested PDF/A or PDF/UA-1 conformance profile.</summary>
    public static Task<PdfConformanceAuditReport> AuditPdfConformanceAsync(
        string pdfPath, PdfConformanceProfile profile, CancellationToken cancellationToken = default) =>
        MorionPdf.AuditConformanceAsync(pdfPath, profile, cancellationToken);

    /// <summary>Asynchronously reads Optional Content Groups (OCG layers) defined in a PDF file on disk.</summary>
    public static Task<IReadOnlyList<PdfOptionalLayerInfo>> ReadPdfOptionalLayersAsync(
        string pdfPath, CancellationToken cancellationToken = default) =>
        MorionPdf.ReadOptionalLayersAsync(pdfPath, cancellationToken);

    /// <summary>Asynchronously updates visibility of named Optional Content Groups (OCG layers) in a PDF file on disk.</summary>
    public static Task SetPdfOptionalLayerVisibilityAsync(
        string inputPdfPath, string outputPdfPath, IReadOnlyDictionary<string, bool> visibilityByLayerName, CancellationToken cancellationToken = default) =>
        MorionPdf.SetOptionalLayerVisibilityAsync(inputPdfPath, outputPdfPath, visibilityByLayerName, cancellationToken);

    /// <summary>Asynchronously appends PAdES LTV (<c>/DSS</c> and <c>/VRI</c>) materials to a PDF file on disk.</summary>
    public static Task AppendPdfLtvValidationDataAsync(
        string inputPdfPath, string outputPdfPath, PdfLtvValidationData validationData, CancellationToken cancellationToken = default) =>
        MorionPdf.AppendLtvValidationDataAsync(inputPdfPath, outputPdfPath, validationData, cancellationToken);

    /// <summary>Asynchronously appends an RFC 3161 PAdES <c>/DocTimeStamp</c> incremental update to a PDF file on disk.</summary>
    public static Task AppendPdfDocumentTimestampAsync(
        string inputPdfPath, string outputPdfPath, PdfDocumentTimestampOptions options, Func<byte[], byte[]> tsaSignCallback, CancellationToken cancellationToken = default) =>
        MorionPdf.AppendDocumentTimestampAsync(inputPdfPath, outputPdfPath, options, tsaSignCallback, cancellationToken);

    /// <summary>Asynchronously inspects PAdES LTV (<c>/DSS</c>, <c>/VRI</c>, <c>/DocTimeStamp</c>) metadata in a PDF file on disk.</summary>
    public static Task<PdfLtvInspectionInfo> InspectPdfLtvAsync(
        string pdfPath, CancellationToken cancellationToken = default) =>
        MorionPdf.InspectLtvAsync(pdfPath, cancellationToken);

    /// <summary>Asynchronously signs an in-memory PDF using an X.509 certificate.</summary>
    public static Task<byte[]> SignPdfWithCertificateAsync(
        byte[] pdfBytes, X509Certificate2 certificate, PdfCertificateSignOptions? options = null, CancellationToken cancellationToken = default) =>
        MorionPdf.SignWithCertificateAsync(pdfBytes, certificate, options, cancellationToken);

    /// <summary>Asynchronously signs a PDF file on disk using an X.509 certificate and writes the signed output.</summary>
    public static Task SignPdfWithCertificateToFileAsync(
        string inputPdfPath, string outputPdfPath, X509Certificate2 certificate, PdfCertificateSignOptions? options = null, CancellationToken cancellationToken = default) =>
        MorionPdf.SignWithCertificateToFileAsync(inputPdfPath, outputPdfPath, certificate, options, cancellationToken);

    /// <summary>Asynchronously verifies all digital signatures and document timestamps in an in-memory PDF.</summary>
    public static Task<PdfDocumentSignatureVerificationReport> VerifyPdfSignaturesAsync(
        byte[] pdfBytes, PdfSignatureVerificationOptions? options = null, CancellationToken cancellationToken = default) =>
        MorionPdf.VerifySignaturesAsync(pdfBytes, options, cancellationToken);

    /// <summary>Asynchronously verifies all digital signatures and document timestamps in a PDF file on disk.</summary>
    public static Task<PdfDocumentSignatureVerificationReport> VerifyPdfSignaturesAsync(
        string pdfPath, PdfSignatureVerificationOptions? options = null, CancellationToken cancellationToken = default) =>
        MorionPdf.VerifySignaturesAsync(pdfPath, options, cancellationToken);
}
