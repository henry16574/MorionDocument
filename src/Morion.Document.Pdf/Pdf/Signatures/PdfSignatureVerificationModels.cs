using System;
using System.Collections.Generic;
using System.Security.Cryptography.X509Certificates;

namespace Morion.Document.Pdf;

/// <summary>
/// Detected or achieved PAdES (ETSI EN 319 142) / PKCS#7 conformance level for a PDF digital signature.
/// </summary>
public enum PdfPadesLevel
{
    /// <summary>No valid cryptographic CMS signature detected.</summary>
    None = 0,

    /// <summary>Classic ISO 32000-1 PKCS#7 detached signature without PAdES <c>signingCertificateV2</c> attribute.</summary>
    BasicPkcs7 = 1,

    /// <summary>PAdES Baseline-B (<c>B-B</c>): detached CAdES signature including <c>id-aa-signingCertificateV2</c>.</summary>
    PadesBB = 2,

    /// <summary>PAdES Baseline-T (<c>B-T</c>): <c>B-B</c> signature with a valid RFC 3161 timestamp token or covering <c>/DocTimeStamp</c>.</summary>
    PadesBT = 3,

    /// <summary>PAdES Baseline-LT (<c>B-LT</c>): <c>B-T</c>/<c>B-B</c> signature with embedded <c>/DSS</c> (<c>/Certs</c>, <c>/OCSPs</c>, <c>/CRLs</c>, <c>/VRI</c>) validation materials.</summary>
    PadesBLt = 4,

    /// <summary>PAdES Baseline-LTA (<c>B-LTA</c>): <c>B-LT</c> validation materials protected by a covering RFC 3161 <c>/DocTimeStamp</c>.</summary>
    PadesBLta = 5
}

/// <summary>
/// Supported cryptographic hash algorithms for pure-BCL X.509 / CMS PDF digital signing.
/// </summary>
public enum PdfSignatureHashAlgorithm
{
    /// <summary>SHA-256 (recommended default).</summary>
    Sha256 = 0,

    /// <summary>SHA-384.</summary>
    Sha384 = 1,

    /// <summary>SHA-512.</summary>
    Sha512 = 2
}

/// <summary>
/// Options configuring X.509 certificate-based detached CMS / PAdES PDF digital signing.
/// </summary>
public sealed class PdfCertificateSignOptions
{
    /// <summary>Interactive signature field name (<c>/T</c>).</summary>
    public string FieldName { get; set; } = "Signature1";

    /// <summary>Optional display name of the signer (<c>/Name</c>).</summary>
    public string? SignerName { get; set; }

    /// <summary>Optional signing reason (<c>/Reason</c>).</summary>
    public string? Reason { get; set; }

    /// <summary>Optional signing location (<c>/Location</c>).</summary>
    public string? Location { get; set; }

    /// <summary>Optional signer contact information (<c>/ContactInfo</c>).</summary>
    public string? ContactInfo { get; set; }

    /// <summary>
    /// Deterministic UTC signing timestamp encoded in <c>/M</c> and CMS <c>signingTime</c>.
    /// Defaults to <c>2026-01-01T00:00:00Z</c> when omitted.
    /// </summary>
    public DateTime? SigningTimeUtc { get; set; }

    /// <summary>Reserved byte capacity inside <c>/Contents &lt;...&gt;</c>. Defaults to 16,384 bytes.</summary>
    public int SignatureReserveBytes { get; set; } = 16384;

    /// <summary>1-based page number on which to place the signature widget annotation.</summary>
    public int PageNumber1Based { get; set; } = 1;

    /// <summary>Optional visible widget rectangle in PDF bottom-left points; <see langword="null"/> emits an invisible widget.</summary>
    public PdfRect? VisibleRect { get; set; }

    /// <summary>PDF signature <c>/SubFilter</c> (defaults to <c>ETSI.CAdES.detached</c>).</summary>
    public string SubFilter { get; set; } = "ETSI.CAdES.detached";

    /// <summary>Hash algorithm used for CMS message digest and signature calculation.</summary>
    public PdfSignatureHashAlgorithm HashAlgorithm { get; set; } = PdfSignatureHashAlgorithm.Sha256;

    /// <summary>
    /// When <see langword="true"/> (default), embeds RFC 5035 <c>id-aa-signingCertificateV2</c> in signed attributes
    /// to satisfy PAdES B-B conformance.
    /// </summary>
    public bool IncludePadesEssCertIdV2 { get; set; } = true;

    /// <summary>Optional intermediate or root CA certificates embedded into the CMS <c>certificates</c> set.</summary>
    public IReadOnlyList<X509Certificate2>? AdditionalCertificates { get; set; }

    /// <summary>
    /// Optional RFC 3161 TSA callback invoked with the digest (computed with <see cref="HashAlgorithm"/>) of the CMS <c>SignerInfo</c> signature bytes.
    /// When provided, the returned DER-encoded <c>TimeStampToken</c> is embedded as <c>id-aa-signatureTimeStampToken</c> (PAdES B-T).
    /// </summary>
    public Func<byte[], byte[]>? TimestampTokenCallback { get; set; }
}

/// <summary>
/// Options controlling cryptographic and certificate-chain verification of signed PDF documents.
/// </summary>
public sealed class PdfSignatureVerificationOptions
{
    /// <summary>Optional read options (such as decryption password) used when opening the PDF.</summary>
    public PdfReadOptions? ReadOptions { get; set; }

    /// <summary>
    /// Optional custom trusted root certificates. When non-empty, certificate chain validation uses
    /// <see cref="X509ChainTrustMode.CustomRootTrust"/> against these roots instead of the OS trust store.
    /// </summary>
    public IReadOnlyList<X509Certificate2>? TrustedRootCertificates { get; set; }

    /// <summary>Optional additional intermediate certificates provided by the caller to assist chain building.</summary>
    public IReadOnlyList<X509Certificate2>? AdditionalCertificates { get; set; }

    /// <summary>Certificate revocation checking mode (defaults to <see cref="X509RevocationMode.NoCheck"/> for deterministic offline verification).</summary>
    public X509RevocationMode RevocationMode { get; set; } = X509RevocationMode.NoCheck;

    /// <summary>Optional fixed UTC verification timestamp evaluated during X.509 chain validation.</summary>
    public DateTime? VerificationTimeUtc { get; set; }

    /// <summary>Whether to execute X.509 certificate chain validation (defaults to <see langword="true"/>).</summary>
    public bool ValidateCertificateChain { get; set; } = true;
}

/// <summary>
/// Per-signature cryptographic, byte-range, timestamp, and certificate-chain verification result.
/// </summary>
/// <param name="FieldName">Signature field name (<c>/T</c>).</param>
/// <param name="IsDocumentTimestamp"><see langword="true"/> when the entry is an RFC 3161 <c>/DocTimeStamp</c>.</param>
/// <param name="Filter">Signature handler filter (e.g. <c>Adobe.PPKLite</c>).</param>
/// <param name="SubFilter">Signature sub-filter (e.g. <c>ETSI.CAdES.detached</c> or <c>ETSI.RFC3161</c>).</param>
/// <param name="SignerSubject">Signer certificate subject distinguished name.</param>
/// <param name="SignerIssuer">Signer certificate issuer distinguished name.</param>
/// <param name="SignerSerialNumberHex">Signer certificate serial number in uppercase hex.</param>
/// <param name="DigestAlgorithmOid">CMS digest algorithm OID.</param>
/// <param name="SignatureAlgorithmOid">CMS signature algorithm OID.</param>
/// <param name="SigningTimeUtc">Declared CMS <c>signingTime</c> attribute value, if present.</param>
/// <param name="TimestampUtc">Verified RFC 3161 <c>genTime</c>, if present.</param>
/// <param name="ByteRange">Four-element <c>/ByteRange</c> array.</param>
/// <param name="CoversWholeDocument"><see langword="true"/> when the signed <c>/ByteRange</c> reaches the end of the PDF file.</param>
/// <param name="HasSubsequentIncrementalUpdates"><see langword="true"/> when bytes exist after the signed <c>/ByteRange</c>.</param>
/// <param name="IsByteRangeValid"><see langword="true"/> when <c>/ByteRange</c> strictly brackets the <c>/Contents</c> hex payload without overlap or bounds errors.</param>
/// <param name="IsDigestValid"><see langword="true"/> when the signed PDF bytes match the CMS <c>messageDigest</c> (or <c>TSTInfo.messageImprint</c>).</param>
/// <param name="IsCryptographicallyValid"><see langword="true"/> when the CMS RSA/ECDSA signature verifies against the signer certificate's public key.</param>
/// <param name="IsCertificateChainValid"><see langword="true"/> when X.509 chain validation succeeds (or when chain validation is disabled).</param>
/// <param name="IsTimestampValid"><see langword="true"/> when no timestamp is present or when the embedded/document timestamp verifies cleanly.</param>
/// <param name="PadesLevel">Classified PAdES / PKCS#7 conformance level.</param>
/// <param name="IsValid"><see langword="true"/> when byte range, digest, cryptography, timestamp, and chain checks all pass.</param>
/// <param name="ChainStatusMessages">Diagnostic messages reported by <see cref="X509Chain"/>.</param>
/// <param name="Diagnostics">Human-readable verification notes or failure reasons.</param>
public sealed record PdfSignatureVerificationResult(
    string FieldName,
    bool IsDocumentTimestamp,
    string Filter,
    string SubFilter,
    string? SignerSubject,
    string? SignerIssuer,
    string? SignerSerialNumberHex,
    string? DigestAlgorithmOid,
    string? SignatureAlgorithmOid,
    DateTime? SigningTimeUtc,
    DateTime? TimestampUtc,
    IReadOnlyList<long> ByteRange,
    bool CoversWholeDocument,
    bool HasSubsequentIncrementalUpdates,
    bool IsByteRangeValid,
    bool IsDigestValid,
    bool IsCryptographicallyValid,
    bool IsCertificateChainValid,
    bool IsTimestampValid,
    PdfPadesLevel PadesLevel,
    bool IsValid,
    IReadOnlyList<string> ChainStatusMessages,
    IReadOnlyList<string> Diagnostics);

/// <summary>
/// Aggregate verification report across all digital signatures and document timestamps in a PDF.
/// </summary>
/// <param name="TotalSignatures">Total count of <c>/Sig</c> and <c>/DocTimeStamp</c> entries inspected.</param>
/// <param name="AllCryptographicallyValid"><see langword="true"/> when at least one signature exists and every entry passes byte-range, digest, signature, and timestamp verification.</param>
/// <param name="AllTrusted"><see langword="true"/> when every entry passes full verification including certificate chain trust.</param>
/// <param name="HighestPadesLevel">Highest <see cref="PdfPadesLevel"/> observed among valid document signatures.</param>
/// <param name="Signatures">Ordered per-signature verification results.</param>
public sealed record PdfDocumentSignatureVerificationReport(
    int TotalSignatures,
    bool AllCryptographicallyValid,
    bool AllTrusted,
    PdfPadesLevel HighestPadesLevel,
    IReadOnlyList<PdfSignatureVerificationResult> Signatures);
