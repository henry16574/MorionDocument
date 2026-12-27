using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf;

/// <summary>
/// Long-Term Validation (PAdES B-LT / B-LTA) revocation and certificate materials embedded into a PDF
/// <c>/Catalog /DSS</c> Document Security Store and per-signature <c>/VRI</c> entry.
/// </summary>
public sealed class PdfLtvValidationData
{
    /// <summary>Gets the collection of DER-encoded X.509 certificates to store under <c>/DSS /Certs</c>.</summary>
    public IList<byte[]> Certificates { get; } = [];

    /// <summary>Gets the collection of DER-encoded OCSP responses to store under <c>/DSS /OCSPs</c>.</summary>
    public IList<byte[]> OcspResponses { get; } = [];

    /// <summary>Gets the collection of DER-encoded X.509 CRLs to store under <c>/DSS /CRLs</c>.</summary>
    public IList<byte[]> Crls { get; } = [];

    /// <summary>
    /// Gets or sets the optional raw CMS/PKCS#7 signature bytes used to compute the uppercase SHA-1 key
    /// for a <c>/VRI</c> (Validation-Related Information) entry targeting a specific signature.
    /// </summary>
    public byte[]? SignatureBytesForVri { get; set; }
}

/// <summary>Options controlling creation of an RFC 3161 PAdES <c>/DocTimeStamp</c> incremental update.</summary>
public sealed class PdfDocumentTimestampOptions
{
    /// <summary>Gets or sets the invisible signature field name created for the timestamp widget.</summary>
    public string FieldName { get; set; } = "DocTimeStamp1";

    /// <summary>Gets or sets the reserved binary payload byte capacity inside <c>/Contents</c>.</summary>
    public int ReserveBytes { get; set; } = 8192;

    /// <summary>Gets or sets the deterministic signing timestamp recorded in the <c>/M</c> entry (defaults to 2026-01-01T00:00:00Z).</summary>
    public DateTime? TimestampUtc { get; set; }

    /// <summary>
    /// Gets or sets whether the SHA-256 digest of the <c>/ByteRange</c> bytes is passed to the TSA signer callback
    /// instead of the raw concatenation of signed PDF byte ranges.
    /// </summary>
    public bool PassSha256DigestToCallback { get; set; }
}

/// <summary>Inspection report describing PAdES LTV (<c>/DSS</c>, <c>/VRI</c>, <c>/DocTimeStamp</c>) structures in a PDF.</summary>
/// <param name="HasDss"><see langword="true"/> when catalog <c>/DSS</c> dictionary exists.</param>
/// <param name="CertificateCount">Count of embedded certificates in <c>/DSS /Certs</c>.</param>
/// <param name="OcspCount">Count of embedded OCSP responses in <c>/DSS /OCSPs</c>.</param>
/// <param name="CrlCount">Count of embedded CRLs in <c>/DSS /CRLs</c>.</param>
/// <param name="VriEntryCount">Count of signature hashes indexed inside <c>/DSS /VRI</c>.</param>
/// <param name="VriHashes">Uppercase hex SHA-1 signature hashes registered inside <c>/DSS /VRI</c>.</param>
/// <param name="DocumentTimestampCount">Count of <c>/DocTimeStamp</c> (<c>/ETSI.RFC3161</c>) entries found in <c>/AcroForm /Fields</c>.</param>
/// <param name="IsLtvEnabled"><see langword="true"/> when both <c>/DSS</c> validation materials and at least one <c>/DocTimeStamp</c> exist.</param>
public sealed record PdfLtvInspectionInfo(
    bool HasDss,
    int CertificateCount,
    int OcspCount,
    int CrlCount,
    int VriEntryCount,
    IReadOnlyList<string> VriHashes,
    int DocumentTimestampCount,
    bool IsLtvEnabled);
