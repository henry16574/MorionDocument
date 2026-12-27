using System;
using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Signatures;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>Audits an in-memory PDF document against the requested PDF/A or PDF/UA-1 conformance profile.</summary>
    public static PdfConformanceAuditReport AuditPdfConformance(byte[] pdfBytes, PdfConformanceProfile profile) =>
        MorionPdf.AuditConformance(pdfBytes, profile);

    /// <summary>Audits a PDF file on disk against the requested PDF/A or PDF/UA-1 conformance profile.</summary>
    public static PdfConformanceAuditReport AuditPdfConformance(string pdfPath, PdfConformanceProfile profile) =>
        MorionPdf.AuditConformance(pdfPath, profile);

    /// <summary>Reads Optional Content Groups (OCG layers) defined in an in-memory PDF document.</summary>
    public static IReadOnlyList<PdfOptionalLayerInfo> ReadPdfOptionalLayers(byte[] pdfBytes) =>
        MorionPdf.ReadOptionalLayers(pdfBytes);

    /// <summary>Reads Optional Content Groups (OCG layers) defined in a PDF file on disk.</summary>
    public static IReadOnlyList<PdfOptionalLayerInfo> ReadPdfOptionalLayers(string pdfPath) =>
        MorionPdf.ReadOptionalLayers(pdfPath);

    /// <summary>Updates default visibility of named Optional Content Groups (OCG layers) via a lossless incremental update.</summary>
    public static byte[] SetPdfOptionalLayerVisibility(byte[] pdfBytes, IReadOnlyDictionary<string, bool> visibilityByLayerName) =>
        MorionPdf.SetOptionalLayerVisibility(pdfBytes, visibilityByLayerName);

    /// <summary>Updates default visibility of named Optional Content Groups (OCG layers) on a PDF file and writes the result.</summary>
    public static void SetPdfOptionalLayerVisibility(string inputPdfPath, string outputPdfPath, IReadOnlyDictionary<string, bool> visibilityByLayerName) =>
        MorionPdf.SetOptionalLayerVisibility(inputPdfPath, outputPdfPath, visibilityByLayerName);

    /// <summary>Appends PAdES Long-Term Validation (<c>/DSS</c> and <c>/VRI</c>) materials via an incremental PDF update.</summary>
    public static byte[] AppendPdfLtvValidationData(byte[] pdfBytes, PdfLtvValidationData validationData) =>
        MorionPdf.AppendLtvValidationData(pdfBytes, validationData);

    /// <summary>Appends PAdES Long-Term Validation (<c>/DSS</c> and <c>/VRI</c>) materials to a PDF file on disk.</summary>
    public static void AppendPdfLtvValidationData(string inputPdfPath, string outputPdfPath, PdfLtvValidationData validationData) =>
        MorionPdf.AppendLtvValidationData(inputPdfPath, outputPdfPath, validationData);

    /// <summary>Appends an RFC 3161 PAdES <c>/DocTimeStamp</c> (<c>/ETSI.RFC3161</c>) incremental signature update.</summary>
    public static byte[] AppendPdfDocumentTimestamp(byte[] pdfBytes, PdfDocumentTimestampOptions options, Func<byte[], byte[]> tsaSignCallback) =>
        MorionPdf.AppendDocumentTimestamp(pdfBytes, options, tsaSignCallback);

    /// <summary>Appends an RFC 3161 PAdES <c>/DocTimeStamp</c> incremental update to a PDF file on disk.</summary>
    public static void AppendPdfDocumentTimestamp(string inputPdfPath, string outputPdfPath, PdfDocumentTimestampOptions options, Func<byte[], byte[]> tsaSignCallback) =>
        MorionPdf.AppendDocumentTimestamp(inputPdfPath, outputPdfPath, options, tsaSignCallback);

    /// <summary>Inspects PAdES LTV (<c>/DSS</c>, <c>/VRI</c>, <c>/DocTimeStamp</c>) metadata in an in-memory PDF document.</summary>
    public static PdfLtvInspectionInfo InspectPdfLtv(byte[] pdfBytes) =>
        MorionPdf.InspectLtv(pdfBytes);

    /// <summary>Inspects PAdES LTV (<c>/DSS</c>, <c>/VRI</c>, <c>/DocTimeStamp</c>) metadata in a PDF file on disk.</summary>
    public static PdfLtvInspectionInfo InspectPdfLtv(string pdfPath) =>
        MorionPdf.InspectLtv(pdfPath);

    /// <summary>Inspects Tagged PDF logical structure nodes beneath catalog <c>/StructTreeRoot</c>.</summary>
    public static IReadOnlyList<PdfStructureElementInfo> ReadPdfStructureTree(byte[] pdfBytes, int maxNodes = 64) =>
        MorionPdf.ReadStructureTree(pdfBytes, maxNodes);

    /// <summary>Signs an existing PDF document using an X.509 certificate's RSA or ECDSA private key.</summary>
    public static byte[] SignPdfWithCertificate(byte[] pdfBytes, X509Certificate2 certificate, PdfCertificateSignOptions? options = null) =>
        MorionPdf.SignWithCertificate(pdfBytes, certificate, options);

    /// <summary>Reads <paramref name="inputPdfPath"/>, signs it using <paramref name="certificate"/>, and writes to <paramref name="outputPdfPath"/>.</summary>
    public static void SignPdfWithCertificateToFile(string inputPdfPath, string outputPdfPath, X509Certificate2 certificate, PdfCertificateSignOptions? options = null) =>
        MorionPdf.SignWithCertificateToFile(inputPdfPath, outputPdfPath, certificate, options);

    /// <summary>Cryptographically verifies all digital signatures and RFC 3161 document timestamps in an in-memory PDF.</summary>
    public static PdfDocumentSignatureVerificationReport VerifyPdfSignatures(byte[] pdfBytes, PdfSignatureVerificationOptions? options = null) =>
        MorionPdf.VerifySignatures(pdfBytes, options);

    /// <summary>Cryptographically verifies all digital signatures and RFC 3161 document timestamps in a PDF file on disk.</summary>
    public static PdfDocumentSignatureVerificationReport VerifyPdfSignatures(string pdfPath, PdfSignatureVerificationOptions? options = null) =>
        MorionPdf.VerifySignatures(pdfPath, options);
}
