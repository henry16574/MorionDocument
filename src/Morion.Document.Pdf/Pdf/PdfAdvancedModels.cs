using System;
using System.Collections.Generic;

namespace Morion.Document.Pdf;

/// <summary>
/// ISO 32000 PDF Standard Security Handler user access permission flags (<c>/P</c>).
/// </summary>
[Flags]
public enum PdfPermissions
{
    /// <summary>Disallow all user-restricted operations.</summary>
    None = 0,

    /// <summary>Allow printing the document (low resolution if <see cref="PrintHighRes"/> is unset).</summary>
    PrintLowRes = 1 << 2,

    /// <summary>Allow modifying document contents other than annotations and form fields.</summary>
    ModifyContents = 1 << 3,

    /// <summary>Allow copying or extracting text and graphics.</summary>
    CopyContent = 1 << 4,

    /// <summary>Allow adding or modifying text annotations and filling interactive form fields.</summary>
    ModifyAnnotations = 1 << 5,

    /// <summary>Allow filling existing interactive form fields (including signature fields).</summary>
    FillForms = 1 << 8,

    /// <summary>Allow extracting text and graphics for accessibility tools.</summary>
    ExtractAccessibility = 1 << 9,

    /// <summary>Allow assembling the document (insert, rotate, or delete pages and create bookmarks).</summary>
    AssembleDocument = 1 << 10,

    /// <summary>Allow high-resolution printing.</summary>
    PrintHighRes = 1 << 11,

    /// <summary>Grant all standard user permissions.</summary>
    All = PrintLowRes | ModifyContents | CopyContent | ModifyAnnotations |
          FillForms | ExtractAccessibility | AssembleDocument | PrintHighRes
}

/// <summary>
/// Supported ISO 32000 write-time encryption algorithms for PDF output.
/// </summary>
public enum PdfEncryptionAlgorithm
{
    /// <summary>ISO 32000-2 AES-256-CBC (<c>V=5, R=6, /AESV3</c>) with Algorithm 2.B hardened key derivation.</summary>
    Aes256 = 0,

    /// <summary>ISO 32000-1 AES-128-CBC (<c>V=4, R=4, /AESV2</c>) with per-object MD5-derived 128-bit keys.</summary>
    Aes128 = 1,

    /// <summary>Adobe ExtensionLevel 3 AES-256-CBC (<c>V=5, R=5, /AESV3</c>).</summary>
    Aes256R5 = 2
}

/// <summary>
/// Configuration for encrypting a generated PDF document at write time.
/// </summary>
public sealed class PdfEncryptionOptions
{
    /// <summary>Optional password required to open the PDF. Empty or <see langword="null"/> allows opening without a password while still enforcing permissions.</summary>
    public string? UserPassword { get; set; }

    /// <summary>Owner password granting full unrestricted access to the PDF.</summary>
    public string OwnerPassword { get; set; } = string.Empty;

    /// <summary>User access permissions encoded in the <c>/P</c> entry.</summary>
    public PdfPermissions Permissions { get; set; } = PdfPermissions.All;

    /// <summary>Encryption cipher and security handler revision.</summary>
    public PdfEncryptionAlgorithm Algorithm { get; set; } = PdfEncryptionAlgorithm.Aes256;

    /// <summary>When <see langword="false"/>, leaves the XMP <c>/Metadata</c> stream unencrypted (<c>/EncryptMetadata false</c>).</summary>
    public bool EncryptMetadata { get; set; } = true;

    /// <summary>
    /// Converts <see cref="Permissions"/> into the signed 32-bit ISO 32000 <c>/P</c> integer with required reserved bits set.
    /// </summary>
    public int ToPdfPermissionInt()
    {
        // ISO 32000-1 Table 22: bits 1-2 must be 0; bits 7-8 and 13-32 must be 1.
        const uint reservedHighMask = 0xFFFFF0C0u;
        const uint allowedBitsMask = 0x00000F3Cu;
        uint combined = reservedHighMask | ((uint)Permissions & allowedBitsMask);
        return unchecked((int)combined);
    }
}

/// <summary>
/// Represents a document outline (bookmark) entry pointing to a 1-based page number.
/// </summary>
/// <param name="Title">Display text shown in PDF reader navigation panels.</param>
/// <param name="PageNumber1Based">1-based target page number.</param>
/// <param name="Level">1-based nesting depth (1 = top-level bookmark, 2 = child of previous level-1 bookmark, etc.).</param>
public sealed record PdfBookmarkItem(string Title, int PageNumber1Based, int Level = 1);

/// <summary>
/// Represents an explicit clickable link annotation (<c>/Subtype /Link</c>) placed on a PDF page.
/// </summary>
/// <param name="PageNumber1Based">1-based page number where the clickable region appears.</param>
/// <param name="Rect">Clickable bounding rectangle in PDF bottom-left coordinates (points).</param>
/// <param name="Uri">External URI target (emits <c>/S /URI</c>) when non-null.</param>
/// <param name="TargetPageNumber1Based">Internal 1-based destination page (emits <c>/Dest [page 0 R /Fit]</c>) when non-null.</param>
public sealed record PdfLinkAnnotationDefinition(
    int PageNumber1Based,
    PdfRect Rect,
    string? Uri = null,
    int? TargetPageNumber1Based = null);

/// <summary>
/// Options controlling PDF merging operations.
/// </summary>
public sealed class PdfMergeOptions
{
    /// <summary>Target PDF specification version for the merged output.</summary>
    public PdfVersion TargetVersion { get; set; } = PdfVersion.Pdf17;

    /// <summary>Optional title metadata override for the merged document.</summary>
    public string? Title { get; set; }

    /// <summary>Optional author metadata override for the merged document.</summary>
    public string? Author { get; set; }

    /// <summary>Optional read options (such as decryption password) applied when opening input PDFs.</summary>
    public PdfReadOptions? ReadOptions { get; set; }

    /// <summary>Whether to emit a PDF 1.5+ Cross-Reference Stream (<see langword="true"/>) or classic xref table.</summary>
    public bool UseXrefStream { get; set; } = true;
}

/// <summary>
/// Options configuring the detached PKCS#7 / PAdES digital signature pipeline.
/// </summary>
public sealed class PdfDigitalSignatureOptions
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
    /// Deterministic UTC signing timestamp encoded in <c>/M</c>.
    /// Defaults to <c>2026-01-01T00:00:00Z</c> when omitted so signing pipelines can remain fully deterministic.
    /// </summary>
    public DateTime? SigningTimeUtc { get; set; }

    /// <summary>
    /// When <see langword="true"/>, computes the SHA-256 digest of the signed <c>/ByteRange</c> bytes and passes
    /// that 32-byte digest to the signing delegate. When <see langword="false"/> (default), passes the exact
    /// concatenated signed byte sequence directly to the delegate.
    /// </summary>
    public bool PassSha256DigestToCallback { get; set; }

    /// <summary>
    /// Maximum raw CMS/PKCS#7 signature payload capacity in bytes reserved in <c>/Contents &lt;...&gt;</c>
    /// (hex-encoded as <c>2 * SignatureReserveBytes</c> ASCII characters). Defaults to 8,192 bytes.
    /// </summary>
    public int SignatureReserveBytes { get; set; } = 8192;

    /// <summary>1-based page number on which to place the signature widget annotation.</summary>
    public int PageNumber1Based { get; set; } = 1;

    /// <summary>
    /// Optional visible widget rectangle in PDF bottom-left points. When <see langword="null"/>, emits a
    /// zero-area invisible signature widget <c>[0 0 0 0]</c>.
    /// </summary>
    public PdfRect? VisibleRect { get; set; }

    /// <summary>Optional sub-filter override (defaults to <c>adbe.pkcs7.detached</c>; e.g. <c>ETSI.CAdES.detached</c>).</summary>
    public string SubFilter { get; set; } = "adbe.pkcs7.detached";
}

/// <summary>
/// Parsed digital signature dictionary inspection result extracted from a signed PDF.
/// </summary>
/// <param name="FieldName">Signature field name (<c>/T</c>).</param>
/// <param name="Filter">Signature handler filter (e.g. <c>Adobe.PPKLite</c>).</param>
/// <param name="SubFilter">Signature encoding sub-filter (e.g. <c>adbe.pkcs7.detached</c>).</param>
/// <param name="SignerName">Optional signer display name (<c>/Name</c>).</param>
/// <param name="Reason">Optional signing reason (<c>/Reason</c>).</param>
/// <param name="Location">Optional signing location (<c>/Location</c>).</param>
/// <param name="ByteRange">Four-element <c>/ByteRange [off1 len1 off2 len2]</c> array.</param>
/// <param name="SignatureContentsBytes">Decoded raw bytes extracted from <c>/Contents &lt;...&gt;</c> (including any trailing zero padding).</param>
/// <param name="SignedRangeBytes">Exact concatenated PDF bytes covered by <paramref name="ByteRange"/>.</param>
public sealed record PdfDigitalSignatureInfo(
    string FieldName,
    string Filter,
    string SubFilter,
    string? SignerName,
    string? Reason,
    string? Location,
    IReadOnlyList<long> ByteRange,
    byte[] SignatureContentsBytes,
    byte[] SignedRangeBytes);

/// <summary>
/// Internal visual overlay metadata attached to a table cell (e.g., Excel conditional formatting data bars).
/// </summary>
internal sealed record PdfTableCellVisualOverlay(double DataBarFraction, string DataBarColorHex);

/// <summary>
/// Internal vertical-merge metadata describing cell spans and covered continuation slots.
/// </summary>
internal sealed class PdfTableMergeMetadata
{
    public HashSet<(int Row, int Col)> CoveredCells { get; } = [];
    public Dictionary<(int Row, int Col), PdfTableCellVisualOverlay> CellOverlays { get; } = [];
}

/// <summary>
/// Internal clickable link annotation generated during layout or explicitly registered on a document.
/// </summary>
internal sealed record PdfLinkAnnotation(int PageIndex, PdfRect Rect, string? Uri, int? TargetPage1Based);
