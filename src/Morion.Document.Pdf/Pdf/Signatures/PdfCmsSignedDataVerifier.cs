using System;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Morion.Document.Pdf.Signatures;

internal sealed record PdfCmsVerificationOutcome(
    bool IsValidCms,
    bool IsDigestValid,
    bool IsCryptographicallyValid,
    bool IsCertificateChainValid,
    bool IsTimestampValid,
    bool HasSigningCertificateV2,
    bool HasEmbeddedTimestampToken,
    string? SignerSubject,
    string? SignerIssuer,
    string? SignerSerialNumberHex,
    string? DigestAlgorithmOid,
    string? SignatureAlgorithmOid,
    DateTime? SigningTimeUtc,
    DateTime? TimestampUtc,
    byte[]? SignatureBytes,
    IReadOnlyList<string> ChainStatusMessages,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<byte[]>? EmbeddedCrls = null,
    IReadOnlyList<byte[]>? EmbeddedCertificatesDer = null,
    byte[]? SignerCertificateDer = null);

/// <summary>
/// Pure-BCL ASN.1 BER/DER verifier for RFC 5652 Detached CMS <c>SignedData</c> and RFC 3161 <c>TSTInfo</c>
/// timestamp tokens, supporting RSA, ECDSA, <c>id-aa-signingCertificateV2</c>, and offline <see cref="X509Chain"/> trust validation.
/// </summary>
internal static class PdfCmsSignedDataVerifier
{
    private const string OidSha1WithRsa = "1.2.840.113549.1.1.5";
    private const string OidRsaPss = "1.2.840.113549.1.1.10";
    private const string OidEcdsaWithSha1 = "1.2.840.10045.4.1";
    private const string OidTimeStampingEku = "1.3.6.1.5.5.7.3.8";
    public static PdfCmsVerificationOutcome VerifyCms(
        byte[] rawContentsBytes,
        byte[] signedDocumentBytes,
        bool isDocumentTimestamp,
        PdfSignatureVerificationOptions options,
        IReadOnlyList<X509Certificate2>? dssCertificates = null,
        DateTime? verificationTimeOverrideUtc = null)
    {
        var diagnostics = new List<string>();
        var chainMessages = new List<string>();

        if (rawContentsBytes.Length < 8)
        {
            diagnostics.Add("Signature /Contents payload is empty or too short.");
            return EmptyFail(diagnostics);
        }

        byte[] cmsBytes;
        try
        {
            AsnDecoder.ReadEncodedValue(rawContentsBytes, AsnEncodingRules.BER, out _, out _, out int consumed);
            cmsBytes = rawContentsBytes[..consumed];
        }
        catch (AsnContentException ex)
        {
            diagnostics.Add($"Invalid ASN.1 CMS header in /Contents: {ex.Message}");
            return EmptyFail(diagnostics);
        }

        return VerifyCmsCore(
            cmsBytes,
            signedDocumentBytes,
            expectedOuterDigestTarget: null,
            isDocumentTimestamp,
            options,
            dssCertificates,
            verificationTimeOverrideUtc,
            diagnostics,
            chainMessages);
    }

    private static PdfCmsVerificationOutcome VerifyCmsCore(
        byte[] cmsBytes,
        byte[]? signedDocumentBytes,
        byte[]? expectedOuterDigestTarget,
        bool isDocumentTimestamp,
        PdfSignatureVerificationOptions options,
        IReadOnlyList<X509Certificate2>? dssCertificates,
        DateTime? verificationTimeOverrideUtc,
        List<string> diagnostics,
        List<string> chainMessages)
    {
        var ownedCerts = new List<X509Certificate2>();
        try
        {
            var reader = new AsnReader(cmsBytes, AsnEncodingRules.BER);
            AsnReader contentInfo = reader.ReadSequence();
            string outerContentType = contentInfo.ReadObjectIdentifier();
            if (!string.Equals(outerContentType, PdfCmsSignedDataBuilder.OidIdSignedData, StringComparison.Ordinal))
            {
                diagnostics.Add($"Unexpected CMS ContentType '{outerContentType}'; expected id-signedData.");
                return EmptyFail(diagnostics);
            }

            AsnReader signedDataWrapper = contentInfo.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true));
            AsnReader signedData = signedDataWrapper.ReadSequence();

            _ = signedData.ReadInteger(); // CMSVersion
            _ = signedData.ReadSetOf(); // digestAlgorithms

            AsnReader encapInfo = signedData.ReadSequence();
            string encapContentType = encapInfo.ReadObjectIdentifier();
            byte[]? encapContentBytes = null;
            if (encapInfo.HasData && encapInfo.PeekTag() == new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true))
            {
                AsnReader eContentWrap = encapInfo.ReadSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true));
                encapContentBytes = eContentWrap.ReadOctetString();
            }

            var cmsCerts = new List<X509Certificate2>();
            if (signedData.HasData && signedData.PeekTag() == new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true))
            {
                AsnReader certSet = signedData.ReadSetOf(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true));
                while (certSet.HasData)
                {
                    ReadOnlyMemory<byte> certDer = certSet.ReadEncodedValue();
                    try
                    {
                        X509Certificate2 loaded = X509CertificateLoader.LoadCertificate(certDer.Span);
                        ownedCerts.Add(loaded);
                        cmsCerts.Add(loaded);
                    }
                    catch (CryptographicException ex)
                    {
                        diagnostics.Add($"Skipped unreadable embedded certificate: {ex.Message}");
                    }
                }
            }

            // Parse crls [1] IMPLICIT RevocationInfoChoices if present
            var embeddedCrls = new List<byte[]>();
            if (signedData.HasData && signedData.PeekTag() == new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true))
            {
                AsnReader crlSet = signedData.ReadSetOf(new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true));
                while (crlSet.HasData)
                {
                    ReadOnlyMemory<byte> crlDer = crlSet.ReadEncodedValue();
                    if (!crlDer.IsEmpty)
                        embeddedCrls.Add(crlDer.ToArray());
                }
            }

            AsnReader signerInfos = signedData.ReadSetOf();
            if (!signerInfos.HasData)
            {
                diagnostics.Add("CMS SignedData contains zero SignerInfo entries.");
                return EmptyFail(diagnostics);
            }

            AsnReader signerInfo = signerInfos.ReadSequence();
            _ = signerInfo.ReadInteger(); // SignerInfo version

            // SignerIdentifier (IssuerAndSerialNumber SEQUENCE or subjectKeyIdentifier [0])
            byte[]? sidIssuerRaw = null;
            BigInteger? sidSerial = null;
            byte[]? sidSki = null;
            Asn1Tag sidTag = signerInfo.PeekTag();
            if (sidTag == Asn1Tag.Sequence)
            {
                AsnReader ias = signerInfo.ReadSequence();
                sidIssuerRaw = ias.ReadEncodedValue().ToArray();
                sidSerial = ias.ReadInteger();
            }
            else if (sidTag.TagClass == TagClass.ContextSpecific && sidTag.TagValue == 0)
            {
                sidSki = signerInfo.ReadOctetString(sidTag);
            }
            else
            {
                diagnostics.Add($"Unsupported SignerIdentifier tag {sidTag}.");
                return EmptyFail(diagnostics);
            }

            string digestAlgOid = ReadAlgorithmOid(signerInfo);
            HashAlgorithmName? hashAlg = ResolveHashAlgorithmFromOid(digestAlgOid);
            if (hashAlg is null)
            {
                diagnostics.Add($"Unsupported CMS digest algorithm OID '{digestAlgOid}'.");
                return EmptyFail(diagnostics);
            }

            byte[]? signedAttrsForVerify = null;
            byte[]? declaredMsgDigest = null;
            string? declaredContentType = null;
            DateTime? signingTimeUtc = null;
            bool hasEssCertIdV2 = false;
            byte[]? essCertIdV2Hash = null;
            string? essCertIdV2HashAlgOid = null;

            if (signerInfo.HasData && signerInfo.PeekTag() == new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true))
            {
                ReadOnlyMemory<byte> rawAttrs = signerInfo.ReadEncodedValue();
                signedAttrsForVerify = rawAttrs.ToArray();
                signedAttrsForVerify[0] = 0x31; // Re-tag [0] IMPLICIT -> SET for RFC 5652 verification

                var attrSetReader = new AsnReader(signedAttrsForVerify, AsnEncodingRules.BER);
                AsnReader attrs = attrSetReader.ReadSetOf();
                while (attrs.HasData)
                {
                    ParseSignedAttribute(
                        attrs.ReadSequence(),
                        ref declaredContentType,
                        ref declaredMsgDigest,
                        ref signingTimeUtc,
                        ref hasEssCertIdV2,
                        ref essCertIdV2Hash,
                        ref essCertIdV2HashAlgOid);
                }
            }

            (string sigAlgOid, ReadOnlyMemory<byte> sigAlgParams) = ReadAlgorithmIdentifier(signerInfo);
            byte[] signatureValue = signerInfo.ReadOctetString();

            byte[]? embeddedTimestampToken = null;
            if (signerInfo.HasData && signerInfo.PeekTag() == new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true))
            {
                AsnReader unsignedAttrs = signerInfo.ReadSetOf(new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true));
                while (unsignedAttrs.HasData)
                {
                    AsnReader attr = unsignedAttrs.ReadSequence();
                    string oid = attr.ReadObjectIdentifier();
                    AsnReader vals = attr.ReadSetOf();
                    if (string.Equals(oid, PdfCmsSignedDataBuilder.OidSignatureTimeStampToken, StringComparison.Ordinal) && vals.HasData)
                    {
                        embeddedTimestampToken = vals.ReadEncodedValue().ToArray();
                    }
                }
            }

            // Locate signer certificate
            X509Certificate2? signerCert = FindSignerCertificate(
                cmsCerts, dssCertificates, options.AdditionalCertificates, sidIssuerRaw, sidSerial, sidSki);

            if (signerCert is null)
            {
                diagnostics.Add("Signer certificate could not be located in CMS certificates or supplied stores.");
            }

            if (hasEssCertIdV2)
            {
                HashAlgorithmName? essHashAlg = string.IsNullOrEmpty(essCertIdV2HashAlgOid)
                    ? HashAlgorithmName.SHA256
                    : ResolveHashAlgorithmFromOid(essCertIdV2HashAlgOid);

                if (signerCert is null || essCertIdV2Hash is null || essHashAlg is null)
                {
                    hasEssCertIdV2 = false;
                    diagnostics.Add("PAdES ESSCertIDv2 attribute is missing certHash, uses an unsupported hash algorithm, or lacks a matching signer certificate.");
                }
                else
                {
                    byte[] actualCertHash = PdfCmsSignedDataBuilder.HashBytes(essHashAlg.Value, signerCert.RawData);
                    if (!actualCertHash.AsSpan().SequenceEqual(essCertIdV2Hash))
                    {
                        hasEssCertIdV2 = false;
                        diagnostics.Add("PAdES ESSCertIDv2 certificate hash does not match the signer certificate.");
                    }
                }
            }

            // Digest & RFC 5652 §5.3 contentType verification
            bool isTst = isDocumentTimestamp || string.Equals(encapContentType, PdfCmsSignedDataBuilder.OidTstInfo, StringComparison.Ordinal);
            bool contentTypeValid = true;
            if (!string.Equals(encapContentType, PdfCmsSignedDataBuilder.OidIdData, StringComparison.Ordinal) &&
                (signedAttrsForVerify is null || declaredMsgDigest is null))
            {
                contentTypeValid = false;
                diagnostics.Add($"RFC 5652 §5.3 requires signedAttrs with contentType and messageDigest when eContentType is '{encapContentType}'.");
            }
            if (signedAttrsForVerify is not null &&
                (string.IsNullOrEmpty(declaredContentType) || !string.Equals(declaredContentType, encapContentType, StringComparison.Ordinal)))
            {
                contentTypeValid = false;
                diagnostics.Add($"CMS signed contentType attribute '{declaredContentType ?? "<missing>"}' does not match encapsulated contentType '{encapContentType}'.");
            }

            bool detachedContentValid = isTst || encapContentBytes is null;
            if (!detachedContentValid)
            {
                diagnostics.Add("Detached PDF CMS signature must not embed encapsulated eContent payload.");
            }

            // Signature verification
            bool isCryptoValid = false;
            if (signerCert is not null)
            {
                byte[] dataToVerify = signedAttrsForVerify
                    ?? (isTst
                        ? (encapContentBytes ?? signedDocumentBytes ?? [])
                        : (expectedOuterDigestTarget ?? signedDocumentBytes ?? []));
                isCryptoValid = VerifySignatureWithCert(signerCert, dataToVerify, signatureValue, hashAlg.Value, sigAlgOid, sigAlgParams.Span, diagnostics);
            }

            bool isDigestValid;
            DateTime? tstGenTimeUtc = null;
            if (isTst)
            {
                if (encapContentBytes is null)
                {
                    diagnostics.Add("RFC 3161 TimeStampToken is missing encapsulated TSTInfo payload.");
                    isDigestValid = false;
                }
                else
                {
                    isDigestValid = contentTypeValid && VerifyTstInfoAndDigest(
                        encapContentBytes,
                        expectedOuterDigestTarget ?? signedDocumentBytes,
                        hashAlg.Value,
                        declaredMsgDigest,
                        out tstGenTimeUtc,
                        diagnostics);
                }
            }
            else if (signedAttrsForVerify is null)
            {
                // RFC 5652 §5.3: When signedAttrs is omitted on a detached PDF signature, the signature directly covers the PDF byte range.
                isDigestValid = contentTypeValid && detachedContentValid && isCryptoValid;
                if (!isDigestValid && contentTypeValid && detachedContentValid)
                    diagnostics.Add("Direct signature verification over document content failed.");
            }
            else
            {
                byte[] targetBytes = expectedOuterDigestTarget ?? signedDocumentBytes ?? [];
                byte[] computed = PdfCmsSignedDataBuilder.HashBytes(hashAlg.Value, targetBytes);
                bool msgDigestMatch = declaredMsgDigest is not null && computed.AsSpan().SequenceEqual(declaredMsgDigest);
                if (!msgDigestMatch)
                    diagnostics.Add("Document digest does not match CMS messageDigest attribute.");
                isDigestValid = contentTypeValid && detachedContentValid && msgDigestMatch;
            }

            // Optional embedded signatureTimeStampToken verification
            bool hasTimestampToken = embeddedTimestampToken is { Length: > 0 };
            bool isTimestampValid = true;
            DateTime? effectiveTimestampUtc = isDigestValid && isCryptoValid ? tstGenTimeUtc : null;
            if (hasTimestampToken)
            {
                var tsDiags = new List<string>();
                var tsChainMsgs = new List<string>();
                PdfCmsVerificationOutcome tsOutcome = VerifyCmsCore(
                    embeddedTimestampToken!,
                    signedDocumentBytes: null,
                    expectedOuterDigestTarget: signatureValue,
                    isDocumentTimestamp: true,
                    options: options,
                    dssCertificates: dssCertificates,
                    verificationTimeOverrideUtc: verificationTimeOverrideUtc,
                    diagnostics: tsDiags,
                    chainMessages: tsChainMsgs);

                isTimestampValid = tsOutcome.IsValidCms &&
                                   tsOutcome.IsDigestValid &&
                                   tsOutcome.IsCryptographicallyValid &&
                                   tsOutcome.IsCertificateChainValid;
                effectiveTimestampUtc = isTimestampValid ? tsOutcome.TimestampUtc : null;
                if (!isTimestampValid)
                    diagnostics.AddRange(tsDiags);
            }

            // RFC 3161 §2.3 requires TSA certificates to carry id-kp-timeStamping EKU.
            bool hasRequiredTsaEku = !isTst || (signerCert is not null && HasTimeStampingEku(signerCert));
            if (!hasRequiredTsaEku)
            {
                diagnostics.Add($"RFC 3161 TSA certificate lacks required id-kp-timeStamping EKU ({OidTimeStampingEku}).");
            }

            // Certificate chain verification
            bool isChainValid = hasRequiredTsaEku;
            if (options.ValidateCertificateChain)
            {
                if (signerCert is null)
                {
                    isChainValid = false;
                }
                else
                {
                    DateTime? evalTime = isTst
                        ? (verificationTimeOverrideUtc ?? options.VerificationTimeUtc ?? effectiveTimestampUtc)
                        : (effectiveTimestampUtc ?? verificationTimeOverrideUtc ?? options.VerificationTimeUtc);
                    bool built = VerifyCertificateChain(
                        signerCert, cmsCerts, dssCertificates, options, evalTime, chainMessages);
                    if (!built)
                    {
                        isChainValid = false;
                        diagnostics.Add($"X.509 certificate chain validation failed ({string.Join("; ", chainMessages)}).");
                    }
                }
            }

            return new PdfCmsVerificationOutcome(
                IsValidCms: true,
                IsDigestValid: isDigestValid,
                IsCryptographicallyValid: isCryptoValid,
                IsCertificateChainValid: isChainValid,
                IsTimestampValid: isTimestampValid && hasRequiredTsaEku,
                HasSigningCertificateV2: hasEssCertIdV2,
                HasEmbeddedTimestampToken: hasTimestampToken && isTimestampValid,
                SignerSubject: signerCert?.Subject,
                SignerIssuer: signerCert?.Issuer,
                SignerSerialNumberHex: signerCert?.SerialNumber,
                DigestAlgorithmOid: digestAlgOid,
                SignatureAlgorithmOid: sigAlgOid,
                SigningTimeUtc: signingTimeUtc,
                TimestampUtc: isChainValid ? effectiveTimestampUtc : null,
                SignatureBytes: signatureValue,
                ChainStatusMessages: chainMessages,
                Diagnostics: diagnostics,
                EmbeddedCrls: embeddedCrls,
                EmbeddedCertificatesDer: cmsCerts.ConvertAll(static c => (byte[])c.RawData.Clone()),
                SignerCertificateDer: signerCert is null ? null : (byte[])signerCert.RawData.Clone());
        }
        catch (Exception ex) when (ex is AsnContentException or CryptographicException)
        {
            diagnostics.Add($"Failed to parse CMS signature: {ex.Message}");
            return EmptyFail(diagnostics);
        }
        finally
        {
            foreach (X509Certificate2 c in ownedCerts)
                c.Dispose();
        }
    }

    private static bool VerifyTstInfoAndDigest(
        byte[] tstInfoBytes,
        byte[]? imprintTargetBytes,
        HashAlgorithmName cmsHashAlg,
        byte[]? declaredCmsDigest,
        out DateTime? genTimeUtc,
        List<string> diagnostics)
    {
        genTimeUtc = null;
        if (declaredCmsDigest is not null)
        {
            byte[] tstCmsDigest = PdfCmsSignedDataBuilder.HashBytes(cmsHashAlg, tstInfoBytes);
            if (!tstCmsDigest.AsSpan().SequenceEqual(declaredCmsDigest))
            {
                diagnostics.Add("RFC 3161 TSTInfo digest does not match CMS messageDigest.");
                return false;
            }
        }

        var tstReader = new AsnReader(tstInfoBytes, AsnEncodingRules.BER);
        AsnReader tstSeq = tstReader.ReadSequence();
        _ = tstSeq.ReadInteger(); // version
        _ = tstSeq.ReadObjectIdentifier(); // policy

        AsnReader imprintSeq = tstSeq.ReadSequence();
        string imprintAlgOid = ReadAlgorithmOid(imprintSeq);
        byte[] hashedMessage = imprintSeq.ReadOctetString();

        _ = tstSeq.ReadInteger(); // serialNumber
        genTimeUtc = tstSeq.ReadGeneralizedTime().UtcDateTime;

        HashAlgorithmName? imprintAlg = ResolveHashAlgorithmFromOid(imprintAlgOid);
        if (imprintAlg is null || imprintTargetBytes is null)
        {
            diagnostics.Add($"Unsupported RFC 3161 messageImprint algorithm '{imprintAlgOid}'.");
            return false;
        }

        byte[] actualImprint = PdfCmsSignedDataBuilder.HashBytes(imprintAlg.Value, imprintTargetBytes);
        if (!actualImprint.AsSpan().SequenceEqual(hashedMessage))
        {
            diagnostics.Add("RFC 3161 TSTInfo messageImprint does not match signed payload.");
            return false;
        }

        return true;
    }

    private static bool VerifySignatureWithCert(
        X509Certificate2 cert,
        byte[] data,
        byte[] signature,
        HashAlgorithmName cmsHashAlg,
        string sigAlgOid,
        ReadOnlySpan<byte> sigAlgParams,
        List<string> diagnostics)
    {
        if (!TryResolveSignatureAlgorithm(sigAlgOid, sigAlgParams, cmsHashAlg, out HashAlgorithmName effectiveHash, out bool isRsa, out bool isEcdsa, out bool usePss))
        {
            diagnostics.Add($"Unsupported or mismatched CMS signatureAlgorithm OID '{sigAlgOid}'.");
            return false;
        }

        if (effectiveHash != cmsHashAlg)
        {
            diagnostics.Add($"CMS SignerInfo digestAlgorithm '{cmsHashAlg.Name}' does not match signatureAlgorithm hash '{effectiveHash.Name}'.");
            return false;
        }

        if (isRsa)
        {
            using RSA? rsa = cert.GetRSAPublicKey();
            if (rsa is null)
            {
                diagnostics.Add($"CMS signatureAlgorithm '{sigAlgOid}' requires an RSA public key.");
                return false;
            }

            RSASignaturePadding padding = usePss ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1;
            if (rsa.VerifyData(data, signature, effectiveHash, padding))
                return true;
            diagnostics.Add($"RSA ({(usePss ? "PSS" : "PKCS#1")}) signature verification failed.");
            return false;
        }

        if (isEcdsa)
        {
            using ECDsa? ecdsa = cert.GetECDsaPublicKey();
            if (ecdsa is null)
            {
                diagnostics.Add($"CMS signatureAlgorithm '{sigAlgOid}' requires an ECDSA public key.");
                return false;
            }

            if (ecdsa.VerifyData(data, signature, effectiveHash, DSASignatureFormat.Rfc3279DerSequence))
                return true;
            diagnostics.Add("ECDSA signature verification failed.");
            return false;
        }

        diagnostics.Add($"Unsupported public key algorithm '{cert.GetKeyAlgorithm()}'.");
        return false;
    }

    private static bool TryResolveSignatureAlgorithm(
        string sigAlgOid,
        ReadOnlySpan<byte> sigAlgParams,
        HashAlgorithmName cmsHashAlg,
        out HashAlgorithmName effectiveHash,
        out bool isRsa,
        out bool isEcdsa,
        out bool usePss)
    {
        isRsa = false;
        isEcdsa = false;
        usePss = false;
        effectiveHash = default;

        switch (sigAlgOid)
        {
            case PdfCmsSignedDataBuilder.OidSha256WithRsa:
                isRsa = true; effectiveHash = HashAlgorithmName.SHA256; return true;
            case PdfCmsSignedDataBuilder.OidSha384WithRsa:
                isRsa = true; effectiveHash = HashAlgorithmName.SHA384; return true;
            case PdfCmsSignedDataBuilder.OidSha512WithRsa:
                isRsa = true; effectiveHash = HashAlgorithmName.SHA512; return true;
            case OidSha1WithRsa:
                isRsa = true; effectiveHash = HashAlgorithmName.SHA1; return true;
            case PdfCmsSignedDataBuilder.OidRsaEncryption:
                isRsa = true; effectiveHash = cmsHashAlg; return true;
            case OidRsaPss:
                HashAlgorithmName? pssHash = ParseRsaPssHashAlgorithm(sigAlgParams);
                if (pssHash is null) return false;
                isRsa = true; usePss = true; effectiveHash = pssHash.Value; return true;
            case PdfCmsSignedDataBuilder.OidEcdsaWithSha256:
                isEcdsa = true; effectiveHash = HashAlgorithmName.SHA256; return true;
            case PdfCmsSignedDataBuilder.OidEcdsaWithSha384:
                isEcdsa = true; effectiveHash = HashAlgorithmName.SHA384; return true;
            case PdfCmsSignedDataBuilder.OidEcdsaWithSha512:
                isEcdsa = true; effectiveHash = HashAlgorithmName.SHA512; return true;
            case OidEcdsaWithSha1:
                isEcdsa = true; effectiveHash = HashAlgorithmName.SHA1; return true;
            default:
                return false;
        }
    }

    private static HashAlgorithmName? ParseRsaPssHashAlgorithm(ReadOnlySpan<byte> paramsDer)
    {
        if (paramsDer.IsEmpty)
            return HashAlgorithmName.SHA1;

        try
        {
            var reader = new AsnReader(paramsDer.ToArray(), AsnEncodingRules.BER);
            AsnReader seq = reader.ReadSequence();
            Asn1Tag hashTag = new(TagClass.ContextSpecific, 0, isConstructed: true);
            if (!seq.HasData || seq.PeekTag() != hashTag)
                return HashAlgorithmName.SHA1;

            AsnReader hashWrap = seq.ReadSequence(hashTag);
            AsnReader algId = hashWrap.ReadSequence();
            return ResolveHashAlgorithmFromOid(algId.ReadObjectIdentifier());
        }
        catch (AsnContentException)
        {
            return null;
        }
    }

    private static bool HasTimeStampingEku(X509Certificate2 cert)
    {
        foreach (X509Extension ext in cert.Extensions)
        {
            if (ext is X509EnhancedKeyUsageExtension eku)
            {
                foreach (Oid oid in eku.EnhancedKeyUsages)
                {
                    if (string.Equals(oid.Value, OidTimeStampingEku, StringComparison.Ordinal))
                        return true;
                }
            }
        }
        return false;
    }

    private static bool VerifyCertificateChain(
        X509Certificate2 signerCert,
        List<X509Certificate2> cmsCerts,
        IReadOnlyList<X509Certificate2>? dssCerts,
        PdfSignatureVerificationOptions options,
        DateTime? verificationTimeUtc,
        List<string> chainMessages)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = options.RevocationMode;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
        if (verificationTimeUtc.HasValue)
            chain.ChainPolicy.VerificationTime = verificationTimeUtc.Value;

        if (options.TrustedRootCertificates is { Count: > 0 })
        {
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            foreach (X509Certificate2 root in options.TrustedRootCertificates)
                chain.ChainPolicy.CustomTrustStore.Add(root);
        }

        foreach (X509Certificate2 c in cmsCerts)
            chain.ChainPolicy.ExtraStore.Add(c);
        if (dssCerts is not null)
        {
            foreach (X509Certificate2 c in dssCerts)
                chain.ChainPolicy.ExtraStore.Add(c);
        }
        if (options.AdditionalCertificates is not null)
        {
            foreach (X509Certificate2 c in options.AdditionalCertificates)
                chain.ChainPolicy.ExtraStore.Add(c);
        }

        bool ok = chain.Build(signerCert);
        foreach (X509ChainStatus status in chain.ChainStatus)
        {
            if (status.Status != X509ChainStatusFlags.NoError)
                chainMessages.Add($"{status.Status}: {status.StatusInformation.Trim()}");
        }

        return ok;
    }

    private static void ParseSignedAttribute(
        AsnReader attrSeq,
        ref string? contentType,
        ref byte[]? messageDigest,
        ref DateTime? signingTimeUtc,
        ref bool hasEssCertIdV2,
        ref byte[]? essCertIdV2Hash,
        ref string? essCertIdV2HashAlgOid)
    {
        string oid = attrSeq.ReadObjectIdentifier();
        AsnReader values = attrSeq.ReadSetOf();
        if (!values.HasData) return;

        switch (oid)
        {
            case PdfCmsSignedDataBuilder.OidContentType:
                contentType = values.ReadObjectIdentifier();
                break;
            case PdfCmsSignedDataBuilder.OidMessageDigest:
                messageDigest = values.ReadOctetString();
                break;
            case PdfCmsSignedDataBuilder.OidSigningTime:
                Asn1Tag tag = values.PeekTag();
                signingTimeUtc = tag == Asn1Tag.UtcTime
                    ? values.ReadUtcTime().UtcDateTime
                    : values.ReadGeneralizedTime().UtcDateTime;
                break;
            case PdfCmsSignedDataBuilder.OidSigningCertificateV2:
                hasEssCertIdV2 = true;
                AsnReader scV2 = values.ReadSequence();
                AsnReader certsSeq = scV2.ReadSequence();
                if (certsSeq.HasData)
                {
                    AsnReader essCert = certsSeq.ReadSequence();
                    if (essCert.HasData && essCert.PeekTag() == Asn1Tag.Sequence)
                    {
                        AsnReader hashAlgSeq = essCert.ReadSequence();
                        essCertIdV2HashAlgOid = hashAlgSeq.ReadObjectIdentifier();
                    }
                    if (essCert.HasData && essCert.PeekTag().HasSameClassAndValue(Asn1Tag.PrimitiveOctetString))
                        essCertIdV2Hash = essCert.ReadOctetString();
                }
                break;
        }
    }

    private static X509Certificate2? FindSignerCertificate(
        List<X509Certificate2> cmsCerts,
        IReadOnlyList<X509Certificate2>? dssCerts,
        IReadOnlyList<X509Certificate2>? additionalCerts,
        byte[]? sidIssuerRaw,
        BigInteger? sidSerial,
        byte[]? sidSki)
    {
        IEnumerable<X509Certificate2> AllCandidates()
        {
            foreach (X509Certificate2 c in cmsCerts) yield return c;
            if (dssCerts is not null) foreach (X509Certificate2 c in dssCerts) yield return c;
            if (additionalCerts is not null) foreach (X509Certificate2 c in additionalCerts) yield return c;
        }

        foreach (X509Certificate2 cert in AllCandidates())
        {
            if (sidIssuerRaw is not null && sidSerial.HasValue)
            {
                var certSerial = new BigInteger(cert.GetSerialNumber(), isUnsigned: true, isBigEndian: false);
                if (certSerial == sidSerial.Value && sidIssuerRaw.AsSpan().SequenceEqual(cert.IssuerName.RawData))
                    return cert;
            }
            else if (sidSki is not null)
            {
                foreach (X509Extension ext in cert.Extensions)
                {
                    if (ext is X509SubjectKeyIdentifierExtension skiExt &&
                        skiExt.SubjectKeyIdentifierBytes.Span.SequenceEqual(sidSki))
                    {
                        return cert;
                    }
                }
            }
        }

        return null;
    }

    private static (string Oid, ReadOnlyMemory<byte> Parameters) ReadAlgorithmIdentifier(AsnReader parent)
    {
        AsnReader algSeq = parent.ReadSequence();
        string oid = algSeq.ReadObjectIdentifier();
        ReadOnlyMemory<byte> parameters = algSeq.HasData ? algSeq.ReadEncodedValue() : default;
        return (oid, parameters);
    }

    private static string ReadAlgorithmOid(AsnReader parent) => ReadAlgorithmIdentifier(parent).Oid;

    private static HashAlgorithmName? ResolveHashAlgorithmFromOid(string oid) => oid switch
    {
        PdfCmsSignedDataBuilder.OidSha256 => HashAlgorithmName.SHA256,
        PdfCmsSignedDataBuilder.OidSha384 => HashAlgorithmName.SHA384,
        PdfCmsSignedDataBuilder.OidSha512 => HashAlgorithmName.SHA512,
        PdfCmsSignedDataBuilder.OidSha1 => HashAlgorithmName.SHA1,
        _ => null
    };

    private static PdfCmsVerificationOutcome EmptyFail(List<string> diagnostics) => new(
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
        Diagnostics: diagnostics);
}
