using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Morion.Document.Pdf.Signatures;

/// <summary>
/// Orchestrates X.509 certificate-based PDF signing and full cryptographic / ByteRange / PAdES LTV verification.
/// </summary>
internal static class PdfSignatureVerifier
{
    public static byte[] SignWithCertificate(
        byte[] pdfBytes,
        X509Certificate2 certificate,
        PdfCertificateSignOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(certificate);
        if (!certificate.HasPrivateKey)
            throw new InvalidOperationException("Signing certificate must contain an accessible private key.");

        PdfCertificateSignOptions opts = options ?? new PdfCertificateSignOptions();
        var pipelineOpts = new PdfDigitalSignatureOptions
        {
            FieldName = opts.FieldName,
            SignerName = string.IsNullOrWhiteSpace(opts.SignerName) ? certificate.GetNameInfo(X509NameType.SimpleName, false) : opts.SignerName,
            Reason = opts.Reason,
            Location = opts.Location,
            ContactInfo = opts.ContactInfo,
            SigningTimeUtc = opts.SigningTimeUtc,
            SignatureReserveBytes = Math.Max(1024, opts.SignatureReserveBytes),
            PageNumber1Based = opts.PageNumber1Based,
            VisibleRect = opts.VisibleRect,
            SubFilter = string.IsNullOrWhiteSpace(opts.SubFilter) ? "ETSI.CAdES.detached" : opts.SubFilter,
            PassSha256DigestToCallback = false
        };

        return PdfSignaturePipeline.PrepareAndSign(
            pdfBytes,
            pipelineOpts,
            signedData => PdfCmsSignedDataBuilder.BuildDetachedSignedData(signedData, certificate, opts));
    }

    public static PdfDocumentSignatureVerificationReport Verify(
        byte[] pdfBytes,
        PdfSignatureVerificationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        PdfSignatureVerificationOptions opts = options ?? new PdfSignatureVerificationOptions();

        IReadOnlyList<PdfSignaturePipeline.PdfParsedSignatureEntry> entries =
            PdfSignaturePipeline.ReadAllSignatureEntries(pdfBytes, opts.ReadOptions);
        if (entries.Count == 0)
        {
            return new PdfDocumentSignatureVerificationReport(
                TotalSignatures: 0,
                AllCryptographicallyValid: false,
                AllTrusted: false,
                HighestPadesLevel: PdfPadesLevel.None,
                Signatures: []);
        }

        List<X509Certificate2> dssCerts = LoadDssMaterials(
            pdfBytes, opts.ReadOptions, out List<byte[]> dssOcsps, out List<byte[]> dssCrls, out string? dssLoadError);
        try
        {
            PdfLtvInspectionInfo ltvInfo = PdfLtvSignatureWriter.InspectLtv(pdfBytes, opts.ReadOptions);
            long? dssMaxObjectOffset = dssLoadError is null && ltvInfo.HasDss
                ? PdfLtvSignatureWriter.GetDssMaxObjectByteOffset(pdfBytes, opts.ReadOptions)
                : null;

            var byteRanges = new (bool BrValid, bool CoversWhole, long EndOffset)[entries.Count];
            var rawOutcomes = new PdfCmsVerificationOutcome?[entries.Count];
            var validDocTimestamps = new List<(long EndOffset, DateTime? TimestampUtc)>();
            long maxValidDocTsEnd = 0;

            // Pass 1: Validate /ByteRange for all entries and verify /DocTimeStamp tokens first to establish POE time
            for (int i = 0; i < entries.Count; i++)
            {
                PdfSignaturePipeline.PdfParsedSignatureEntry entry = entries[i];
                bool brValid = ValidateByteRange(pdfBytes, entry.ByteRange, entry.ContentsBytes, out bool coversWhole, out long endOffset);
                byteRanges[i] = (brValid, coversWhole, endOffset);
                if (!entry.IsDocumentTimestamp) continue;

                PdfCmsVerificationOutcome tsOutcome = brValid
                    ? PdfCmsSignedDataVerifier.VerifyCms(
                        entry.ContentsBytes,
                        entry.SignedRangeBytes,
                        isDocumentTimestamp: true,
                        opts,
                        dssCerts)
                    : FailByteRangeOutcome();
                rawOutcomes[i] = tsOutcome;

                if (brValid &&
                    tsOutcome.IsValidCms &&
                    tsOutcome.IsDigestValid &&
                    tsOutcome.IsCryptographicallyValid &&
                    tsOutcome.IsCertificateChainValid)
                {
                    maxValidDocTsEnd = Math.Max(maxValidDocTsEnd, endOffset);
                    validDocTimestamps.Add((endOffset, tsOutcome.TimestampUtc));
                }
            }

            // Pass 2: Verify document signatures using the earliest covering /DocTimeStamp POE when no embedded timestamp is present
            var outcomes = new List<(PdfSignaturePipeline.PdfParsedSignatureEntry Entry, PdfCmsVerificationOutcome Outcome, bool BrValid, bool CoversWhole, long EndOffset, DateTime? CoveringDocTsUtc)>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                PdfSignaturePipeline.PdfParsedSignatureEntry entry = entries[i];
                (bool brValid, bool coversWhole, long endOffset) = byteRanges[i];
                DateTime? coveringDocTsUtc = FindEarliestCoveringTimestampUtc(validDocTimestamps, endOffset);
                PdfCmsVerificationOutcome outcome = rawOutcomes[i] ?? (brValid
                    ? PdfCmsSignedDataVerifier.VerifyCms(
                        entry.ContentsBytes,
                        entry.SignedRangeBytes,
                        isDocumentTimestamp: false,
                        opts,
                        dssCerts,
                        verificationTimeOverrideUtc: coveringDocTsUtc)
                    : FailByteRangeOutcome());

                outcomes.Add((entry, outcome, brValid, coversWhole, endOffset, coveringDocTsUtc));
            }

            var results = new List<PdfSignatureVerificationResult>(outcomes.Count);
            bool allCryptoValid = true;
            bool allTrusted = true;
            PdfPadesLevel highestLevel = PdfPadesLevel.None;

            using PdfReaderDocument fullDoc = PdfReaderDocument.Open(pdfBytes, opts.ReadOptions);

            foreach (var (entry, outcome, brValid, coversWhole, endOffset, coveringDocTsUtc) in outcomes)
            {
                var diags = new List<string>(outcome.Diagnostics);
                if (!brValid)
                    diags.Insert(0, "PDF /ByteRange is invalid, contains non-hex gap bytes, or does not match /Contents.");
                if (dssLoadError is not null)
                    diags.Add(dssLoadError);

                bool hasDisallowedPostSigMod = false;
                if (brValid && !coversWhole)
                {
                    hasDisallowedPostSigMod = DetectSuspiciousPostSignatureModification(
                        pdfBytes, endOffset, fullDoc, opts.ReadOptions, diags);
                }

                var allCrls = new List<byte[]>(dssCrls.Count + (outcome.EmbeddedCrls?.Count ?? 0));
                allCrls.AddRange(dssCrls);
                if (outcome.EmbeddedCrls is { Count: > 0 })
                    allCrls.AddRange(outcome.EmbeddedCrls);

                var ownedExtraCandidates = new List<X509Certificate2>();
                var untrustedExtras = new List<X509Certificate2>(dssCerts.Count);
                untrustedExtras.AddRange(dssCerts);
                if (opts.AdditionalCertificates is { Count: > 0 })
                    untrustedExtras.AddRange(opts.AdditionalCertificates);
                if (outcome.EmbeddedCertificatesDer is { Count: > 0 })
                {
                    foreach (byte[] certDer in outcome.EmbeddedCertificatesDer)
                    {
                        try
                        {
                            X509Certificate2 loaded = X509CertificateLoader.LoadCertificate(certDer);
                            ownedExtraCandidates.Add(loaded);
                            untrustedExtras.Add(loaded);
                        }
                        catch (CryptographicException)
                        {
                            // Ignore malformed embedded cert DER
                        }
                    }
                }

                X509Certificate2? signerCertObj = null;
                if (outcome.SignerCertificateDer is { Length: > 0 })
                {
                    try
                    {
                        signerCertObj = X509CertificateLoader.LoadCertificate(outcome.SignerCertificateDer);
                        ownedExtraCandidates.Add(signerCertObj);
                    }
                    catch (CryptographicException)
                    {
                        signerCertObj = null;
                    }
                }

                bool hasCoveringDocTs = !entry.IsDocumentTimestamp && maxValidDocTsEnd > endOffset;
                bool hasVerifiedTimestamp = (outcome.HasEmbeddedTimestampToken && outcome.IsTimestampValid) || hasCoveringDocTs;

                PdfRevocationStatus revStatus;
                try
                {
                    DateTime? verifiedPoeUtc = outcome.TimestampUtc ?? coveringDocTsUtc;
                    DateTime validationTimeUtc = verifiedPoeUtc ?? opts.VerificationTimeUtc ?? DateTime.UtcNow;
                    revStatus = dssLoadError is null
                        ? PdfRevocationValidator.EvaluateRevocation(
                            outcome.SignerSerialNumberHex,
                            signerCertObj,
                            dssOcsps,
                            allCrls,
                            opts.TrustedRootCertificates,
                            untrustedExtras,
                            opts.ValidateCertificateChain,
                            validationTimeUtc,
                            hasVerifiedTimestamp,
                            diags)
                        : PdfRevocationStatus.NotDetermined;
                }
                finally
                {
                    foreach (X509Certificate2 c in ownedExtraCandidates)
                        c.Dispose();
                }

                bool hasVerifiedRevocation = revStatus == PdfRevocationStatus.Good;
                bool isRevoked = revStatus == PdfRevocationStatus.Revoked;

                bool dssPrecedesDocTs = hasCoveringDocTs && dssMaxObjectOffset.HasValue && dssMaxObjectOffset.Value < maxValidDocTsEnd;
                PdfPadesLevel level = hasDisallowedPostSigMod
                    ? PdfPadesLevel.None
                    : ClassifyPadesLevel(
                        entry, outcome, brValid, hasCoveringDocTs, dssPrecedesDocTs, hasVerifiedRevocation, isRevoked, ltvInfo);

                bool isCryptoAndDigestOk = brValid &&
                                           !hasDisallowedPostSigMod &&
                                           outcome.IsValidCms &&
                                           outcome.IsDigestValid &&
                                           outcome.IsCryptographicallyValid &&
                                           outcome.IsTimestampValid &&
                                           !isRevoked;
                bool isFullyValid = isCryptoAndDigestOk && outcome.IsCertificateChainValid;

                if (!isCryptoAndDigestOk) allCryptoValid = false;
                if (!isFullyValid) allTrusted = false;
                if (isFullyValid && level > highestLevel) highestLevel = level;

                results.Add(new PdfSignatureVerificationResult(
                    FieldName: entry.FieldName,
                    IsDocumentTimestamp: entry.IsDocumentTimestamp,
                    Filter: entry.Filter,
                    SubFilter: entry.SubFilter,
                    SignerSubject: outcome.SignerSubject,
                    SignerIssuer: outcome.SignerIssuer,
                    SignerSerialNumberHex: outcome.SignerSerialNumberHex,
                    DigestAlgorithmOid: outcome.DigestAlgorithmOid,
                    SignatureAlgorithmOid: outcome.SignatureAlgorithmOid,
                    SigningTimeUtc: outcome.SigningTimeUtc,
                    TimestampUtc: outcome.TimestampUtc,
                    ByteRange: entry.ByteRange,
                    CoversWholeDocument: coversWhole,
                    HasSubsequentIncrementalUpdates: brValid && !coversWhole,
                    IsByteRangeValid: brValid,
                    IsDigestValid: brValid && outcome.IsDigestValid,
                    IsCryptographicallyValid: brValid && outcome.IsCryptographicallyValid,
                    IsCertificateChainValid: outcome.IsCertificateChainValid,
                    IsTimestampValid: outcome.IsTimestampValid,
                    PadesLevel: level,
                    IsValid: isFullyValid,
                    ChainStatusMessages: outcome.ChainStatusMessages,
                    Diagnostics: diags));
            }

            return new PdfDocumentSignatureVerificationReport(
                TotalSignatures: results.Count,
                AllCryptographicallyValid: allCryptoValid,
                AllTrusted: allTrusted,
                HighestPadesLevel: highestLevel,
                Signatures: results);
        }
        finally
        {
            foreach (X509Certificate2 c in dssCerts)
                c.Dispose();
        }
    }

    private static PdfPadesLevel ClassifyPadesLevel(
        PdfSignaturePipeline.PdfParsedSignatureEntry entry,
        PdfCmsVerificationOutcome outcome,
        bool brValid,
        bool hasCoveringDocTs,
        bool dssPrecedesDocTs,
        bool hasVerifiedRevocation,
        bool isRevoked,
        PdfLtvInspectionInfo ltvInfo)
    {
        if (!brValid || !outcome.IsValidCms || !outcome.IsDigestValid || !outcome.IsCryptographicallyValid || isRevoked)
            return PdfPadesLevel.None;

        if (entry.IsDocumentTimestamp)
            return outcome.IsCertificateChainValid ? PdfPadesLevel.PadesBT : PdfPadesLevel.None;

        PdfPadesLevel level = outcome.HasSigningCertificateV2 ? PdfPadesLevel.PadesBB : PdfPadesLevel.BasicPkcs7;
        if (level == PdfPadesLevel.BasicPkcs7)
            return level;

        bool hasValidTimestamp = (outcome.HasEmbeddedTimestampToken && outcome.IsTimestampValid) || hasCoveringDocTs;
        if (hasValidTimestamp)
            level = PdfPadesLevel.PadesBT;

        if (outcome.IsCertificateChainValid &&
            hasValidTimestamp &&
            hasVerifiedRevocation &&
            MatchesVriIfPresent(entry.ContentsBytes, outcome.SignatureBytes, ltvInfo))
        {
            level = PdfPadesLevel.PadesBLt;
            if (dssPrecedesDocTs && ltvInfo.IsLtvEnabled)
                level = PdfPadesLevel.PadesBLta;
        }

        return level;
    }

    private static bool MatchesVriIfPresent(byte[] rawContents, byte[]? sigBytes, PdfLtvInspectionInfo ltvInfo)
    {
        if (ltvInfo.VriHashes.Count == 0)
            return true;

        int trimmedLen = rawContents.Length;
        while (trimmedLen > 0 && rawContents[trimmedLen - 1] == 0)
            trimmedLen--;

#pragma warning disable CA5350 // PAdES ISO 32000-2 /DSS /VRI dictionary keys use SHA-1 hex digests
        string cmsHash = Convert.ToHexString(SHA1.HashData(rawContents.AsSpan(0, trimmedLen)));
        string fullHash = Convert.ToHexString(SHA1.HashData(rawContents));
        string? sigHash = sigBytes is { Length: > 0 } ? Convert.ToHexString(SHA1.HashData(sigBytes)) : null;
#pragma warning restore CA5350

        foreach (string h in ltvInfo.VriHashes)
        {
            if (string.Equals(h, cmsHash, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(h, fullHash, StringComparison.OrdinalIgnoreCase) ||
                (sigHash is not null && string.Equals(h, sigHash, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ValidateByteRange(
        byte[] pdfBytes,
        IReadOnlyList<long> br,
        byte[] parsedContentsBytes,
        out bool coversWholeDocument,
        out long endOffset)
    {
        coversWholeDocument = false;
        endOffset = 0;

        if (br.Count != 4) return false;
        long off1 = br[0], len1 = br[1], off2 = br[2], len2 = br[3];
        if (off1 != 0 || len1 <= 0 || off2 <= len1 + 2 || len2 <= 0) return false;
        if (off2 > pdfBytes.Length - len2) return false;

        // /ByteRange must strictly bracket the <hex> /Contents token with no injected non-hex objects in the gap.
        if (pdfBytes[len1] != (byte)'<' || pdfBytes[off2 - 1] != (byte)'>')
            return false;

        int hexStart = (int)(len1 + 1);
        int hexLen = (int)(off2 - 1 - hexStart);
        var decodedGap = new List<byte>((hexLen + 1) / 2);
        int highNibble = -1;
        for (int i = 0; i < hexLen; i++)
        {
            byte b = pdfBytes[hexStart + i];
            if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0 or (byte)'\f')
                continue;

            int nibble = b switch
            {
                >= (byte)'0' and <= (byte)'9' => b - '0',
                >= (byte)'A' and <= (byte)'F' => b - 'A' + 10,
                >= (byte)'a' and <= (byte)'f' => b - 'a' + 10,
                _ => -1
            };
            if (nibble < 0)
                return false;

            if (highNibble < 0)
            {
                highNibble = nibble;
            }
            else
            {
                decodedGap.Add((byte)((highNibble << 4) | nibble));
                highNibble = -1;
            }
        }
        if (highNibble >= 0)
            decodedGap.Add((byte)(highNibble << 4));

        // Verify the hex bytes excluded by /ByteRange match the parsed /Contents bytes (ignoring trailing zero padding).
        int gapTrimmed = decodedGap.Count;
        while (gapTrimmed > 0 && decodedGap[gapTrimmed - 1] == 0) gapTrimmed--;
        int parsedTrimmed = parsedContentsBytes.Length;
        while (parsedTrimmed > 0 && parsedContentsBytes[parsedTrimmed - 1] == 0) parsedTrimmed--;
        if (gapTrimmed == 0 || gapTrimmed != parsedTrimmed)
            return false;
        for (int i = 0; i < gapTrimmed; i++)
        {
            if (decodedGap[i] != parsedContentsBytes[i])
                return false;
        }

        endOffset = off2 + len2;
        coversWholeDocument = true;
        for (long i = endOffset; i < pdfBytes.Length; i++)
        {
            byte b = pdfBytes[i];
            if (b is not ((byte)'\r' or (byte)'\n' or (byte)' '))
            {
                coversWholeDocument = false;
                break;
            }
        }

        return true;
    }

    private static bool DetectSuspiciousPostSignatureModification(
        byte[] fullPdfBytes,
        long signedEndOffset,
        PdfReaderDocument fullDoc,
        PdfReadOptions? readOptions,
        List<string> diagnostics)
    {
        if (signedEndOffset <= 0 || signedEndOffset > fullPdfBytes.Length)
            return true;

        ReadOnlySpan<byte> trailingSlice = fullPdfBytes.AsSpan((int)signedEndOffset);
        if (trailingSlice.IndexOf("startxref"u8) < 0)
        {
            diagnostics.Add("Disallowed post-signature modification: trailing non-whitespace bytes after signed /ByteRange do not form a valid incremental update.");
            return true;
        }

        try
        {
            byte[] signedSnapshot = new byte[signedEndOffset];
            Buffer.BlockCopy(fullPdfBytes, 0, signedSnapshot, 0, (int)signedEndOffset);
            using PdfReaderDocument signedDoc = PdfReaderDocument.Open(signedSnapshot, readOptions);

            if (fullDoc.PageCount != signedDoc.PageCount)
            {
                diagnostics.Add($"Disallowed post-signature modification: page count changed from {signedDoc.PageCount} to {fullDoc.PageCount}.");
                return true;
            }

            // Detect disallowed Catalog action injections (/OpenAction, /AA, /Names) and AcroForm /XFA or /CO tampering
            if (CatalogEntryChanged(signedDoc, fullDoc, "OpenAction") ||
                CatalogEntryChanged(signedDoc, fullDoc, "AA") ||
                CatalogEntryChanged(signedDoc, fullDoc, "Names"))
            {
                diagnostics.Add("Disallowed post-signature modification: Catalog action or /Names dictionary was altered.");
                return true;
            }

            if (AcroFormEntryChanged(signedDoc, fullDoc, "XFA") ||
                AcroFormEntryChanged(signedDoc, fullDoc, "CO"))
            {
                diagnostics.Add("Disallowed post-signature modification: AcroForm /XFA or /CO calculation order was altered.");
                return true;
            }

            for (int p = 1; p <= signedDoc.PageCount; p++)
            {
                PdfReaderPage before = signedDoc.GetPage(p);
                PdfReaderPage after = fullDoc.GetPage(p);

                if (before.RotationDegrees != after.RotationDegrees ||
                    !before.MediaBox.Equals(after.MediaBox) ||
                    !before.CropBox.Equals(after.CropBox))
                {
                    diagnostics.Add($"Disallowed post-signature modification on page {p}: page box or rotation changed.");
                    return true;
                }

                byte[] beforeContent = ExtractCombinedPageContent(signedDoc, before);
                byte[] afterContent = ExtractCombinedPageContent(fullDoc, after);
                if (!beforeContent.AsSpan().SequenceEqual(afterContent))
                {
                    diagnostics.Add($"Disallowed post-signature modification on page {p}: page content stream was altered (possible shadow attack).");
                    return true;
                }

                // Verify Resources dictionary and any referenced indirect resource objects did not change
                byte[] beforeRes = PdfObjectSerializer.SerializeObjectBytes(before.EffectiveResources);
                byte[] afterRes = PdfObjectSerializer.SerializeObjectBytes(after.EffectiveResources);
                if (!beforeRes.AsSpan().SequenceEqual(afterRes) ||
                    IndirectResourcesModified(signedDoc, fullDoc, before.EffectiveResources, out int alteredObjId))
                {
                    diagnostics.Add($"Disallowed post-signature modification on page {p}: page /Resources changed.");
                    return true;
                }
                _ = alteredObjId;

                // Verify existing annotations were not tampered with and any newly added annotations are strictly signature widgets
                List<PdfDict> beforeAnnots = GetResolvedAnnotations(signedDoc, before);
                int beforeAnnotCount = beforeAnnots.Count;
                List<PdfDict> afterAnnots = GetResolvedAnnotations(fullDoc, after);
                if (afterAnnots.Count < beforeAnnotCount)
                {
                    diagnostics.Add($"Disallowed post-signature modification on page {p}: existing annotations were removed.");
                    return true;
                }
                for (int i = 0; i < beforeAnnotCount; i++)
                {
                    if (!IsAllowedExistingAnnotationChange(signedDoc, beforeAnnots[i], fullDoc, afterAnnots[i]))
                    {
                        diagnostics.Add($"Disallowed post-signature modification on page {p}: existing annotation #{i + 1} ('{beforeAnnots[i].GetName("Subtype") ?? "Unknown"}') was altered after signing.");
                        return true;
                    }
                }
                for (int i = beforeAnnotCount; i < afterAnnots.Count; i++)
                {
                    PdfDict added = afterAnnots[i];
                    bool isSigWidget = string.Equals(added.GetName("Subtype"), "Widget", StringComparison.Ordinal) &&
                                       string.Equals(added.GetName("FT"), "Sig", StringComparison.Ordinal);
                    if (!isSigWidget)
                    {
                        diagnostics.Add($"Disallowed post-signature modification on page {p}: non-signature annotation '{added.GetName("Subtype") ?? "Unknown"}' added after signing.");
                        return true;
                    }
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            diagnostics.Add($"Failed to validate post-signature incremental updates: {ex.Message}");
            return true;
        }
    }

    private static bool CatalogEntryChanged(PdfReaderDocument before, PdfReaderDocument after, string key) =>
        DictEntryChanged(before, before.Catalog, after, after.Catalog, key);

    private static bool AcroFormEntryChanged(PdfReaderDocument before, PdfReaderDocument after, string key)
    {
        PdfDict? beforeAf = before.Catalog is not null && before.Catalog.TryGet("AcroForm", out PdfObject? bRaw)
            ? before.ResolveDict(bRaw)
            : null;
        PdfDict? afterAf = after.Catalog is not null && after.Catalog.TryGet("AcroForm", out PdfObject? aRaw)
            ? after.ResolveDict(aRaw)
            : null;
        return DictEntryChanged(before, beforeAf, after, afterAf, key);
    }

    private static bool DictEntryChanged(
        PdfReaderDocument beforeDoc,
        PdfDict? beforeDict,
        PdfReaderDocument afterDoc,
        PdfDict? afterDict,
        string key)
    {
        PdfObject? bObj = null;
        PdfObject? aObj = null;
        bool hasBefore = beforeDict?.TryGet(key, out bObj) == true;
        bool hasAfter = afterDict?.TryGet(key, out aObj) == true;
        if (!hasBefore && !hasAfter) return false;
        if (hasBefore != hasAfter) return true;

        byte[] bBytes = SerializeObjectOrStreamSnapshot(beforeDoc, beforeDoc.Resolve(bObj));
        byte[] aBytes = SerializeObjectOrStreamSnapshot(afterDoc, afterDoc.Resolve(aObj));
        if (!bBytes.AsSpan().SequenceEqual(aBytes))
            return true;

        var refs = new HashSet<int>();
        CollectReferencedObjectIds(beforeDoc, bObj, refs, depth: 0);
        foreach (int id in refs)
        {
            if (!SerializeResolvedObjectSnapshot(beforeDoc, id).AsSpan().SequenceEqual(SerializeResolvedObjectSnapshot(afterDoc, id)))
                return true;
        }
        return false;
    }

    private static byte[] SerializeObjectOrStreamSnapshot(PdfReaderDocument doc, PdfObject? resolved)
    {
        if (resolved is null) return PdfObjectSerializer.SerializeObjectBytes(PdfNull.Instance);
        if (resolved is PdfStream stm) return PdfObjectSerializer.SerializeStream(stm.Dict, doc.GetStreamBytes(stm));
        return PdfObjectSerializer.SerializeObjectBytes(resolved);
    }

    private static byte[] ExtractCombinedPageContent(PdfReaderDocument doc, PdfReaderPage page)
    {
        if (!page.PageDict.TryGet("Contents", out PdfObject? rawContents))
            return [];

        if (doc.ResolveStream(rawContents) is { } single)
            return doc.GetStreamBytes(single);

        if (doc.ResolveArray(rawContents) is { } arr)
        {
            using var ms = new System.IO.MemoryStream();
            foreach (PdfObject item in arr.Items)
            {
                if (doc.ResolveStream(item) is { } stm)
                {
                    byte[] bytes = doc.GetStreamBytes(stm);
                    ms.Write(bytes, 0, bytes.Length);
                    ms.WriteByte((byte)'\n');
                }
            }
            return ms.ToArray();
        }

        return [];
    }

    private static DateTime? FindEarliestCoveringTimestampUtc(
        List<(long EndOffset, DateTime? TimestampUtc)> validDocTimestamps,
        long signatureEndOffset)
    {
        DateTime? best = null;
        foreach ((long tsEnd, DateTime? tsUtc) in validDocTimestamps)
        {
            if (tsEnd <= signatureEndOffset || !tsUtc.HasValue) continue;
            if (!best.HasValue || tsUtc.Value < best.Value)
                best = tsUtc.Value;
        }
        return best;
    }

    private static bool IndirectResourcesModified(
        PdfReaderDocument beforeDoc,
        PdfReaderDocument afterDoc,
        PdfDict resources,
        out int alteredObjectId)
    {
        alteredObjectId = 0;
        var referencedIds = new HashSet<int>();
        CollectReferencedObjectIds(beforeDoc, resources, referencedIds, depth: 0);
        foreach (int objId in referencedIds)
        {
            byte[] beforeBytes = SerializeResolvedObjectSnapshot(beforeDoc, objId);
            byte[] afterBytes = SerializeResolvedObjectSnapshot(afterDoc, objId);
            if (!beforeBytes.AsSpan().SequenceEqual(afterBytes))
            {
                alteredObjectId = objId;
                return true;
            }
        }
        return false;
    }

    private static void CollectReferencedObjectIds(
        PdfReaderDocument doc,
        PdfObject? obj,
        HashSet<int> collected,
        int depth,
        HashSet<int>? seen = null)
    {
        if (obj is null || depth > 6) return;
        seen ??= [];
        switch (obj)
        {
            case PdfIndirectRef iref when iref.ObjectNumber > 0:
                if (!seen.Add(iref.ObjectNumber)) return;
                PdfObject? resolved = doc.ResolveObject(iref.ObjectNumber);
                if (resolved is PdfDict rd && rd.GetName("Type") is "Page" or "Pages" or "Catalog")
                    return;
                collected.Add(iref.ObjectNumber);
                CollectReferencedObjectIds(doc, resolved, collected, depth + 1, seen);
                break;
            case PdfArray arr:
                foreach (PdfObject item in arr.Items)
                    CollectReferencedObjectIds(doc, item, collected, depth + 1, seen);
                break;
            case PdfDict dict:
                foreach (KeyValuePair<string, PdfObject> kvp in dict.Entries)
                {
                    if (kvp.Key is "Parent" or "P") continue;
                    CollectReferencedObjectIds(doc, kvp.Value, collected, depth + 1, seen);
                }
                break;
            case PdfStream stm:
                CollectReferencedObjectIds(doc, stm.Dict, collected, depth + 1, seen);
                break;
        }
    }

    private static byte[] SerializeResolvedObjectSnapshot(PdfReaderDocument doc, int objId)
    {
        PdfObject? resolved = doc.ResolveObject(objId);
        if (resolved is null) return [];
        if (resolved is PdfStream stm)
            return PdfObjectSerializer.SerializeStream(stm.Dict, doc.GetStreamBytes(stm));
        return PdfObjectSerializer.SerializeObjectBytes(resolved);
    }

    private static bool IsAllowedExistingAnnotationChange(
        PdfReaderDocument beforeDoc,
        PdfDict beforeAnnot,
        PdfReaderDocument afterDoc,
        PdfDict afterAnnot)
    {
        byte[] beforeBytes = PdfObjectSerializer.SerializeObjectBytes(beforeAnnot);
        byte[] afterBytes = PdfObjectSerializer.SerializeObjectBytes(afterAnnot);
        if (beforeBytes.AsSpan().SequenceEqual(afterBytes))
        {
            var refs = new HashSet<int>();
            CollectReferencedObjectIds(beforeDoc, beforeAnnot, refs, depth: 0);
            foreach (int objId in refs)
            {
                if (!SerializeResolvedObjectSnapshot(beforeDoc, objId).AsSpan().SequenceEqual(SerializeResolvedObjectSnapshot(afterDoc, objId)))
                    return false;
            }
            return true;
        }

        // Allow filling an existing unsigned /Subtype /Widget /FT /Sig signature field in multi-signer workflows,
        // provided its /Rect and /T were not altered.
        bool wasEmptySigWidget =
            string.Equals(beforeAnnot.GetName("Subtype"), "Widget", StringComparison.Ordinal) &&
            string.Equals(beforeAnnot.GetName("FT"), "Sig", StringComparison.Ordinal) &&
            !beforeAnnot.ContainsKey("V");
        bool isNowSignedSigWidget =
            string.Equals(afterAnnot.GetName("Subtype"), "Widget", StringComparison.Ordinal) &&
            string.Equals(afterAnnot.GetName("FT"), "Sig", StringComparison.Ordinal) &&
            afterAnnot.ContainsKey("V");

        if (!wasEmptySigWidget || !isNowSignedSigWidget)
            return false;

        string? beforeName = beforeAnnot.GetString("T");
        string? afterName = afterAnnot.GetString("T");
        if (!string.Equals(beforeName, afterName, StringComparison.Ordinal))
            return false;

        if (DictEntryChanged(beforeDoc, beforeAnnot, afterDoc, afterAnnot, "A") ||
            DictEntryChanged(beforeDoc, beforeAnnot, afterDoc, afterAnnot, "AA"))
        {
            return false;
        }

        PdfArray? bRect = beforeAnnot.TryGet("Rect", out PdfObject? br) ? beforeDoc.ResolveArray(br) : null;
        PdfArray? aRect = afterAnnot.TryGet("Rect", out PdfObject? ar) ? afterDoc.ResolveArray(ar) : null;
        byte[] bRectBytes = PdfObjectSerializer.SerializeObjectBytes(bRect ?? (PdfObject)PdfNull.Instance);
        byte[] aRectBytes = PdfObjectSerializer.SerializeObjectBytes(aRect ?? (PdfObject)PdfNull.Instance);
        return bRectBytes.AsSpan().SequenceEqual(aRectBytes);
    }

    private static List<PdfDict> GetResolvedAnnotations(PdfReaderDocument doc, PdfReaderPage page)
    {
        var list = new List<PdfDict>();
        if (!page.PageDict.TryGet("Annots", out PdfObject? raw) || doc.ResolveArray(raw) is not { } arr)
            return list;
        foreach (PdfObject item in arr.Items)
        {
            if (doc.ResolveDict(item) is { } d)
                list.Add(d);
        }
        return list;
    }

    private static List<X509Certificate2> LoadDssMaterials(
        byte[] pdfBytes,
        PdfReadOptions? readOptions,
        out List<byte[]> ocspResponses,
        out List<byte[]> crls,
        out string? errorMessage)
    {
        var list = new List<X509Certificate2>();
        ocspResponses = [];
        crls = [];
        errorMessage = null;
        try
        {
            using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
            if (doc.Catalog?.TryGet("DSS", out PdfObject? rawDss) == true &&
                doc.ResolveDict(rawDss) is { } dss)
            {
                if (dss.TryGet("Certs", out PdfObject? rawCerts) && doc.ResolveArray(rawCerts) is { } certsArr)
                {
                    foreach (PdfObject item in certsArr.Items)
                    {
                        if (doc.ResolveStream(item) is not { } stm) continue;
                        byte[] der = doc.GetStreamBytes(stm);
                        if (der.Length == 0) continue;
                        try
                        {
                            list.Add(X509CertificateLoader.LoadCertificate(der));
                        }
                        catch (CryptographicException ex)
                        {
                            errorMessage ??= $"Malformed X.509 certificate entry in /DSS /Certs: {ex.Message}";
                        }
                    }
                }

                ReadDssStreamBlobs(doc, dss, "OCSPs", ocspResponses);
                ReadDssStreamBlobs(doc, dss, "CRLs", crls);
            }
        }
        catch (Exception ex)
        {
            errorMessage = $"Failed to parse /DSS validation materials: {ex.Message}";
            foreach (X509Certificate2 c in list) c.Dispose();
            list.Clear();
            ocspResponses.Clear();
            crls.Clear();
        }
        return list;
    }

    private static void ReadDssStreamBlobs(PdfReaderDocument doc, PdfDict dss, string key, List<byte[]> target)
    {
        if (!dss.TryGet(key, out PdfObject? rawArr) || doc.ResolveArray(rawArr) is not { } arr)
            return;
        foreach (PdfObject item in arr.Items)
        {
            if (doc.ResolveStream(item) is not { } stm) continue;
            byte[] der = doc.GetStreamBytes(stm);
            if (der.Length > 0) target.Add(der);
        }
    }

    private static PdfCmsVerificationOutcome FailByteRangeOutcome() => new(
        IsValidCms: false,
        IsDigestValid: false,
        IsCryptographicallyValid: false,
        IsCertificateChainValid: false,
        IsTimestampValid: false,
        HasSigningCertificateV2: false,
        HasEmbeddedTimestampToken: false,
        SignerSubject: null,
        SignerIssuer: null,
        SignerSerialNumberHex: null,
        DigestAlgorithmOid: null,
        SignatureAlgorithmOid: null,
        SigningTimeUtc: null,
        TimestampUtc: null,
        SignatureBytes: null,
        ChainStatusMessages: [],
        Diagnostics: []);
}
