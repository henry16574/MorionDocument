using System;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Morion.Document.Pdf.Signatures;

internal enum PdfRevocationStatus
{
    NotDetermined = 0,
    Good = 1,
    Revoked = 2
}

/// <summary>
/// Pure-BCL ASN.1 DER parser and cryptographic validator for RFC 6960 OCSP responses and RFC 5280 X.509 CRLs
/// embedded in PDF <c>/DSS</c> dictionaries or CMS <c>SignedData.crls</c>.
/// </summary>
internal static class PdfRevocationValidator
{
    internal const string OidOcspBasic = "1.3.6.1.5.5.7.48.1.1";
    internal const string OidOcspSigningEku = "1.3.6.1.5.5.7.3.9";
    private const string OidRsaPss = "1.2.840.113549.1.1.10";

    private readonly record struct OcspSingleEntry(
        string HashAlgorithmOid,
        byte[] IssuerNameHash,
        byte[] IssuerKeyHash,
        BigInteger Serial,
        int StatusTag,
        DateTime? RevocationTimeUtc,
        DateTime ThisUpdateUtc,
        DateTime? NextUpdateUtc);

    public static PdfRevocationStatus EvaluateRevocation(
        string? signerSerialHex,
        X509Certificate2? signerCertificate,
        IReadOnlyList<byte[]> ocspResponses,
        IReadOnlyList<byte[]> crls,
        IReadOnlyList<X509Certificate2>? trustedRootCertificates,
        IReadOnlyList<X509Certificate2> untrustedExtraCertificates,
        bool validateTrustChain,
        DateTime validationTimeUtc,
        bool hasVerifiedTimestamp,
        List<string> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(signerSerialHex) ||
            !TryParseSerialHex(signerSerialHex, out BigInteger signerSerial))
        {
            return PdfRevocationStatus.NotDetermined;
        }

        DateTime evalTime = validationTimeUtc.ToUniversalTime();
        bool anyGood = false;

        foreach (byte[] ocspDer in ocspResponses)
        {
            PdfRevocationStatus st = CheckOcspResponse(
                ocspDer, signerSerial, signerCertificate, trustedRootCertificates, untrustedExtraCertificates,
                validateTrustChain, evalTime, hasVerifiedTimestamp, diagnostics);
            if (st == PdfRevocationStatus.Revoked)
                return PdfRevocationStatus.Revoked;
            if (st == PdfRevocationStatus.Good)
                anyGood = true;
        }

        foreach (byte[] crlDer in crls)
        {
            PdfRevocationStatus st = CheckCrl(
                crlDer, signerSerial, signerCertificate, trustedRootCertificates, untrustedExtraCertificates,
                validateTrustChain, evalTime, hasVerifiedTimestamp, diagnostics);
            if (st == PdfRevocationStatus.Revoked)
                return PdfRevocationStatus.Revoked;
            if (st == PdfRevocationStatus.Good)
                anyGood = true;
        }

        return anyGood ? PdfRevocationStatus.Good : PdfRevocationStatus.NotDetermined;
    }

    internal static PdfRevocationStatus CheckOcspResponse(
        byte[] ocspDer,
        BigInteger targetSerial,
        X509Certificate2? signerCertificate,
        IReadOnlyList<X509Certificate2>? trustedRootCertificates,
        IReadOnlyList<X509Certificate2> untrustedExtraCertificates,
        bool validateTrustChain,
        DateTime validationTimeUtc,
        bool hasVerifiedTimestamp = true,
        List<string>? diagnostics = null)
    {
        if (ocspDer is null || ocspDer.Length < 4)
            return PdfRevocationStatus.NotDetermined;

        try
        {
            var reader = new AsnReader(ocspDer, AsnEncodingRules.BER);
            AsnReader ocspResp = reader.ReadSequence();

            ReadOnlyMemory<byte> statusBytes = ocspResp.ReadEnumeratedBytes();
            int status = statusBytes.Length == 1 ? statusBytes.Span[0] : -1;
            if (status != 0)
            {
                diagnostics?.Add("OCSP response status is not 'successful' (0).");
                return PdfRevocationStatus.NotDetermined;
            }

            Asn1Tag respBytesTag = new(TagClass.ContextSpecific, 0, isConstructed: true);
            if (!ocspResp.HasData || ocspResp.PeekTag() != respBytesTag)
                return PdfRevocationStatus.NotDetermined;

            AsnReader respBytesWrap = ocspResp.ReadSequence(respBytesTag);
            AsnReader respBytes = respBytesWrap.ReadSequence();
            string respType = respBytes.ReadObjectIdentifier();
            if (!string.Equals(respType, OidOcspBasic, StringComparison.Ordinal))
                return PdfRevocationStatus.NotDetermined;

            byte[] basicDer = respBytes.ReadOctetString();
            return VerifyBasicOcspResponse(
                basicDer, targetSerial, signerCertificate, trustedRootCertificates, untrustedExtraCertificates,
                validateTrustChain, validationTimeUtc.ToUniversalTime(), hasVerifiedTimestamp, diagnostics);
        }
        catch (Exception ex) when (ex is AsnContentException or CryptographicException)
        {
            diagnostics?.Add($"Malformed OCSPResponse DER: {ex.Message}");
            return PdfRevocationStatus.NotDetermined;
        }
    }

    private static PdfRevocationStatus VerifyBasicOcspResponse(
        byte[] basicDer,
        BigInteger targetSerial,
        X509Certificate2? signerCertificate,
        IReadOnlyList<X509Certificate2>? trustedRootCertificates,
        IReadOnlyList<X509Certificate2> untrustedExtraCertificates,
        bool validateTrustChain,
        DateTime validationTimeUtc,
        bool hasVerifiedTimestamp,
        List<string>? diagnostics)
    {
        var embeddedCerts = new List<X509Certificate2>();
        try
        {
            var basicReader = new AsnReader(basicDer, AsnEncodingRules.BER);
            AsnReader basicSeq = basicReader.ReadSequence();

            ReadOnlyMemory<byte> tbsRaw = basicSeq.PeekEncodedValue();
            AsnReader tbsRespData = basicSeq.ReadSequence();

            // Optional version [0] EXPLICIT
            Asn1Tag versionTag = new(TagClass.ContextSpecific, 0, isConstructed: true);
            if (tbsRespData.HasData && tbsRespData.PeekTag() == versionTag)
                _ = tbsRespData.ReadSequence(versionTag);

            // responderID CHOICE { byName [1] EXPLICIT Name, byKey [2] EXPLICIT KeyHash }
            if (!tbsRespData.HasData)
                return PdfRevocationStatus.NotDetermined;

            byte[]? responderByName = null;
            byte[]? responderByKey = null;
            Asn1Tag ridTag = tbsRespData.PeekTag();
            if (ridTag.TagClass == TagClass.ContextSpecific && ridTag.TagValue == 1 && ridTag.IsConstructed)
            {
                AsnReader byNameWrap = tbsRespData.ReadSequence(ridTag);
                responderByName = byNameWrap.ReadEncodedValue().ToArray();
            }
            else if (ridTag.TagClass == TagClass.ContextSpecific && ridTag.TagValue == 2 && ridTag.IsConstructed)
            {
                AsnReader byKeyWrap = tbsRespData.ReadSequence(ridTag);
                responderByKey = byKeyWrap.ReadOctetString();
            }
            else
            {
                diagnostics?.Add($"Unsupported OCSP responderID tag {ridTag}.");
                return PdfRevocationStatus.NotDetermined;
            }

            // producedAt GeneralizedTime
            DateTime producedAtUtc = tbsRespData.ReadGeneralizedTime().UtcDateTime;

            // responses SEQUENCE OF SingleResponse
            var entries = new List<OcspSingleEntry>();
            AsnReader responses = tbsRespData.ReadSequence();
            while (responses.HasData)
            {
                AsnReader single = responses.ReadSequence();
                AsnReader certId = single.ReadSequence();
                AsnReader hashAlgSeq = certId.ReadSequence();
                string hashAlgOid = hashAlgSeq.ReadObjectIdentifier();
                byte[] issuerNameHash = certId.ReadOctetString();
                byte[] issuerKeyHash = certId.ReadOctetString();
                BigInteger entrySerial = certId.ReadInteger();

                Asn1Tag statusTag = single.PeekTag();
                int statusValue = statusTag.TagClass == TagClass.ContextSpecific ? statusTag.TagValue : -1;
                DateTime? revocationTimeUtc = null;
                if (statusValue == 1 && statusTag.IsConstructed)
                {
                    AsnReader revInfo = single.ReadSequence(statusTag);
                    revocationTimeUtc = ReadAsn1Time(revInfo);
                }
                else
                {
                    _ = single.ReadEncodedValue(); // good [0] IMPLICIT NULL or unknown [2]
                }

                DateTime thisUpdate = ReadAsn1Time(single);
                DateTime? nextUpdate = null;
                Asn1Tag nextUpdateTag = new(TagClass.ContextSpecific, 0, isConstructed: true);
                if (single.HasData && single.PeekTag() == nextUpdateTag)
                {
                    AsnReader nuWrap = single.ReadSequence(nextUpdateTag);
                    nextUpdate = ReadAsn1Time(nuWrap);
                }

                entries.Add(new OcspSingleEntry(
                    hashAlgOid, issuerNameHash, issuerKeyHash, entrySerial,
                    statusValue, revocationTimeUtc, thisUpdate, nextUpdate));
            }

            // signatureAlgorithm AlgorithmIdentifier
            AsnReader sigAlgSeq = basicSeq.ReadSequence();
            ReadOnlyMemory<byte> sigAlgParams = default;
            string sigAlgOid = sigAlgSeq.ReadObjectIdentifier();
            if (sigAlgSeq.HasData)
                sigAlgParams = sigAlgSeq.ReadEncodedValue();

            // signature BIT STRING
            byte[] signatureBytes = basicSeq.ReadBitString(out int unusedBits);
            if (unusedBits != 0 || signatureBytes.Length == 0)
            {
                diagnostics?.Add("Invalid OCSP response signature BIT STRING.");
                return PdfRevocationStatus.NotDetermined;
            }

            // Optional [0] EXPLICIT certs SEQUENCE OF Certificate
            Asn1Tag certsTag = new(TagClass.ContextSpecific, 0, isConstructed: true);
            if (basicSeq.HasData && basicSeq.PeekTag() == certsTag)
            {
                AsnReader certsWrap = basicSeq.ReadSequence(certsTag);
                AsnReader certsSeq = certsWrap.ReadSequence();
                while (certsSeq.HasData)
                {
                    ReadOnlyMemory<byte> certDer = certsSeq.ReadEncodedValue();
                    try
                    {
                        embeddedCerts.Add(X509CertificateLoader.LoadCertificate(certDer.Span));
                    }
                    catch (CryptographicException)
                    {
                        // Ignore unreadable embedded OCSP certs
                    }
                }
            }

            var extraPool = new List<X509Certificate2>(embeddedCerts.Count + untrustedExtraCertificates.Count + (trustedRootCertificates?.Count ?? 0));
            extraPool.AddRange(embeddedCerts);
            extraPool.AddRange(untrustedExtraCertificates);
            if (trustedRootCertificates is { Count: > 0 })
                extraPool.AddRange(trustedRootCertificates);

            DateTime responderChainTime = producedAtUtc > validationTimeUtc ? producedAtUtc : validationTimeUtc;

            // Resolve signer's trusted issuer certificate (mandatory to prevent cross-CA OCSP spoofing)
            X509Certificate2? signerIssuerCert = FindTrustedSignerIssuer(
                signerCertificate, trustedRootCertificates, extraPool, validateTrustChain, responderChainTime);
            if (signerCertificate is not null && signerIssuerCert is null)
            {
                diagnostics?.Add("Signer's trusted issuer certificate could not be resolved to validate OCSP CertID and responder authorization.");
                return PdfRevocationStatus.NotDetermined;
            }

            // Locate and cryptographically verify OCSP responder certificate authorized by the trusted signer issuer
            bool signatureValid = VerifyOcspResponderSignature(
                tbsRaw.Span,
                signatureBytes,
                sigAlgOid,
                sigAlgParams.Span,
                responderByName,
                responderByKey,
                signerIssuerCert,
                trustedRootCertificates,
                extraPool,
                validateTrustChain,
                responderChainTime,
                diagnostics);

            if (!signatureValid)
            {
                diagnostics?.Add("OCSP response signature could not be cryptographically verified against an authorized trusted responder/issuer certificate.");
                return PdfRevocationStatus.NotDetermined;
            }

            bool matchedGood = false;
            DateTime? signerNotBeforeUtc = signerCertificate?.NotBefore.ToUniversalTime();
            DateTime? minOcspThisUpdateUtc = signerNotBeforeUtc?.AddMinutes(-5);
            foreach (OcspSingleEntry entry in entries)
            {
                if (entry.Serial != targetSerial)
                    continue;

                if (signerIssuerCert is not null && !MatchesOcspCertIdIssuer(entry, signerIssuerCert, diagnostics))
                    continue;

                if (entry.NextUpdateUtc.HasValue && entry.NextUpdateUtc.Value < entry.ThisUpdateUtc)
                {
                    diagnostics?.Add($"OCSP response for serial {targetSerial:X} has an invalid validity interval (nextUpdate {entry.NextUpdateUtc.Value:O} < thisUpdate {entry.ThisUpdateUtc:O}).");
                    continue;
                }

                if (minOcspThisUpdateUtc.HasValue && entry.ThisUpdateUtc < minOcspThisUpdateUtc.Value)
                {
                    diagnostics?.Add($"OCSP response for serial {targetSerial:X} predates certificate issuance (thisUpdate {entry.ThisUpdateUtc:O} < notBefore {signerNotBeforeUtc!.Value:O}).");
                    continue;
                }

                if (!hasVerifiedTimestamp && validationTimeUtc < entry.ThisUpdateUtc.AddMinutes(-5))
                {
                    diagnostics?.Add($"OCSP response for serial {targetSerial:X} is not yet valid at verification time {validationTimeUtc:O} (thisUpdate {entry.ThisUpdateUtc:O}).");
                    continue;
                }

                if (entry.NextUpdateUtc.HasValue && validationTimeUtc > entry.NextUpdateUtc.Value)
                {
                    diagnostics?.Add($"OCSP response for serial {targetSerial:X} has expired (nextUpdate {entry.NextUpdateUtc.Value:O}).");
                    continue;
                }

                if (entry.StatusTag == 1)
                {
                    if (!hasVerifiedTimestamp || !entry.RevocationTimeUtc.HasValue || entry.RevocationTimeUtc.Value <= validationTimeUtc)
                    {
                        diagnostics?.Add($"OCSP response reports signer certificate serial {targetSerial:X} is REVOKED.");
                        return PdfRevocationStatus.Revoked;
                    }
                    // Revocation occurred strictly after a verified timestamp; still do not treat as Good without post-revocation policy check.
                    diagnostics?.Add($"OCSP reports serial {targetSerial:X} revoked at {entry.RevocationTimeUtc.Value:O} (after verified timestamp {validationTimeUtc:O}).");
                    continue;
                }
                if (entry.StatusTag == 0)
                {
                    matchedGood = true;
                }
            }

            return matchedGood ? PdfRevocationStatus.Good : PdfRevocationStatus.NotDetermined;
        }
        finally
        {
            foreach (X509Certificate2 c in embeddedCerts)
                c.Dispose();
        }
    }

    internal static PdfRevocationStatus CheckCrl(
        byte[] crlDer,
        BigInteger targetSerial,
        X509Certificate2? signerCertificate,
        IReadOnlyList<X509Certificate2>? trustedRootCertificates,
        IReadOnlyList<X509Certificate2> untrustedExtraCertificates,
        bool validateTrustChain,
        DateTime validationTimeUtc,
        bool hasVerifiedTimestamp = true,
        List<string>? diagnostics = null)
    {
        if (crlDer is null || crlDer.Length < 10)
            return PdfRevocationStatus.NotDetermined;

        DateTime evalTime = validationTimeUtc.ToUniversalTime();
        try
        {
            var reader = new AsnReader(crlDer, AsnEncodingRules.BER);
            AsnReader certList = reader.ReadSequence();

            ReadOnlyMemory<byte> tbsRaw = certList.PeekEncodedValue();
            AsnReader tbs = certList.ReadSequence();

            // Optional version INTEGER
            if (tbs.HasData && tbs.PeekTag() == Asn1Tag.Integer)
                _ = tbs.ReadInteger();

            // signature AlgorithmIdentifier inside tbsCertList
            _ = tbs.ReadSequence();
            // issuer Name raw DER
            ReadOnlyMemory<byte> issuerRaw = tbs.ReadEncodedValue();
            // thisUpdate Time
            DateTime thisUpdate = ReadAsn1Time(tbs);

            // optional nextUpdate Time
            DateTime? nextUpdate = null;
            if (tbs.HasData && (tbs.PeekTag() == Asn1Tag.UtcTime || tbs.PeekTag() == Asn1Tag.GeneralizedTime))
                nextUpdate = ReadAsn1Time(tbs);

            // Outer signatureAlgorithm and signatureValue on CertificateList
            AsnReader sigAlgSeq = certList.ReadSequence();
            string sigAlgOid = sigAlgSeq.ReadObjectIdentifier();
            ReadOnlyMemory<byte> sigAlgParams = sigAlgSeq.HasData ? sigAlgSeq.ReadEncodedValue() : default;

            byte[] signatureBytes = certList.ReadBitString(out int unusedBits);
            if (unusedBits != 0 || signatureBytes.Length == 0)
            {
                diagnostics?.Add("Invalid X.509 CRL signatureValue BIT STRING.");
                return PdfRevocationStatus.NotDetermined;
            }

            // Ensure CRL issuer matches signer's issuer DN (RFC 5280 direct CRL)
            if (signerCertificate is not null &&
                !signerCertificate.IssuerName.RawData.AsSpan().SequenceEqual(issuerRaw.Span))
            {
                diagnostics?.Add("X.509 CRL issuer Distinguished Name does not match the signer certificate's issuer.");
                return PdfRevocationStatus.NotDetermined;
            }

            var candidatePool = new List<X509Certificate2>(untrustedExtraCertificates.Count + (trustedRootCertificates?.Count ?? 0));
            if (trustedRootCertificates is { Count: > 0 })
                candidatePool.AddRange(trustedRootCertificates);
            candidatePool.AddRange(untrustedExtraCertificates);

            if (candidatePool.Count == 0)
            {
                diagnostics?.Add("No issuer/candidate certificates available to cryptographically verify X.509 CRL signature.");
                return PdfRevocationStatus.NotDetermined;
            }

            DateTime crlChainTime = thisUpdate > evalTime ? thisUpdate : evalTime;
            bool matchedAnyIssuer = false;
            bool verifiedSignature = false;
            foreach (X509Certificate2 cert in candidatePool)
            {
                if (!cert.SubjectName.RawData.AsSpan().SequenceEqual(issuerRaw.Span))
                    continue;
                matchedAnyIssuer = true;
                if (!HasCrlSignCapability(cert))
                    continue;
                if (validateTrustChain && !VerifyTrustedCertificateChain(cert, trustedRootCertificates, candidatePool, crlChainTime))
                    continue;
                if (VerifySignatureWithPublicKey(cert, tbsRaw.Span, signatureBytes, sigAlgOid, sigAlgParams.Span))
                {
                    verifiedSignature = true;
                    break;
                }
            }

            if (!verifiedSignature)
            {
                diagnostics?.Add(matchedAnyIssuer
                    ? "X.509 CRL cryptographic signature, cRLSign KeyUsage, or trusted chain verification FAILED against matching issuer certificate(s)."
                    : "No trusted candidate issuer certificate matched the X.509 CRL issuer Distinguished Name.");
                return PdfRevocationStatus.NotDetermined;
            }

            if (nextUpdate.HasValue && nextUpdate.Value < thisUpdate)
            {
                diagnostics?.Add($"X.509 CRL has an invalid validity interval (nextUpdate {nextUpdate.Value:O} < thisUpdate {thisUpdate:O}).");
                return PdfRevocationStatus.NotDetermined;
            }

            if (!hasVerifiedTimestamp && evalTime < thisUpdate.AddMinutes(-5))
            {
                diagnostics?.Add($"X.509 CRL is not yet valid at verification time {evalTime:O} (thisUpdate {thisUpdate:O}).");
                return PdfRevocationStatus.NotDetermined;
            }

            if (nextUpdate.HasValue && evalTime > nextUpdate.Value)
            {
                diagnostics?.Add($"X.509 CRL has expired (nextUpdate {nextUpdate.Value:O} < validation time {evalTime:O}).");
                return PdfRevocationStatus.NotDetermined;
            }

            // Optional revokedCertificates SEQUENCE OF RevokedCertificate (defer evaluation until crlExtensions [0] are validated)
            AsnReader? revokedSeq = tbs.HasData && tbs.PeekTag() == Asn1Tag.Sequence ? tbs.ReadSequence() : null;

            // Optional crlExtensions [0] EXPLICIT Extensions (RFC 5280 §5.1.2.6 / §5.2)
            var crlExtTag = new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true);
            if (tbs.HasData && tbs.PeekTag() == crlExtTag)
            {
                AsnReader extExplicit = tbs.ReadSequence(crlExtTag);
                if (!ValidateCrlExtensionsForTarget(extExplicit.ReadSequence(), signerCertificate, diagnostics))
                    return PdfRevocationStatus.NotDetermined;
            }

            if (revokedSeq is not null)
            {
                while (revokedSeq.HasData)
                {
                    AsnReader entry = revokedSeq.ReadSequence();
                    BigInteger revokedSerial = entry.ReadInteger();
                    DateTime? revocationDate = entry.HasData && (entry.PeekTag() == Asn1Tag.UtcTime || entry.PeekTag() == Asn1Tag.GeneralizedTime)
                        ? ReadAsn1Time(entry)
                        : null;
                    if (entry.HasData && entry.PeekTag() == Asn1Tag.Sequence)
                    {
                        AsnReader entryExts = entry.ReadSequence();
                        while (entryExts.HasData)
                        {
                            AsnReader ee = entryExts.ReadSequence();
                            string eeOid = ee.ReadObjectIdentifier();
                            bool eeCrit = ee.HasData && ee.PeekTag() == Asn1Tag.Boolean && ee.ReadBoolean();
                            _ = ee.ReadOctetString();
                            if (string.Equals(eeOid, "2.5.29.29", StringComparison.Ordinal) ||
                                (eeCrit && !string.Equals(eeOid, "2.5.29.21", StringComparison.Ordinal) &&
                                 !string.Equals(eeOid, "2.5.29.24", StringComparison.Ordinal)))
                            {
                                diagnostics?.Add($"X.509 CRL entry contains unhandled critical or indirect extension '{eeOid}'.");
                                return PdfRevocationStatus.NotDetermined;
                            }
                        }
                    }

                    if (revokedSerial == targetSerial)
                    {
                        if (!hasVerifiedTimestamp || !revocationDate.HasValue || revocationDate.Value <= evalTime)
                        {
                            diagnostics?.Add($"CRL reports signer certificate serial {targetSerial:X} is REVOKED.");
                            return PdfRevocationStatus.Revoked;
                        }
                        diagnostics?.Add($"CRL lists serial {targetSerial:X} as revoked at {revocationDate.Value:O} (after verified timestamp {evalTime:O}).");
                        return PdfRevocationStatus.NotDetermined;
                    }
                }
            }

            return PdfRevocationStatus.Good;
        }
        catch (Exception ex) when (ex is AsnContentException or CryptographicException)
        {
            diagnostics?.Add($"Malformed X.509 CRL DER: {ex.Message}");
            return PdfRevocationStatus.NotDetermined;
        }
    }

    private static bool ValidateCrlExtensionsForTarget(
        AsnReader extsSeq,
        X509Certificate2? signerCertificate,
        List<string>? diagnostics)
    {
        while (extsSeq.HasData)
        {
            AsnReader ext = extsSeq.ReadSequence();
            string oid = ext.ReadObjectIdentifier();
            bool critical = ext.HasData && ext.PeekTag() == Asn1Tag.Boolean && ext.ReadBoolean();
            byte[] extVal = ext.ReadOctetString();

            if (string.Equals(oid, "2.5.29.27", StringComparison.Ordinal))
            {
                diagnostics?.Add("Standalone Delta CRL (2.5.29.27) cannot establish authoritative revocation status without Base CRL.");
                return false;
            }

            if (string.Equals(oid, "2.5.29.28", StringComparison.Ordinal))
            {
                if (!IsIssuingDistributionPointCompatible(extVal, signerCertificate, diagnostics))
                    return false;
                continue;
            }

            if (critical)
            {
                diagnostics?.Add($"X.509 CRL contains unrecognized critical extension '{oid}'.");
                return false;
            }
        }

        return true;
    }

    private static bool IsIssuingDistributionPointCompatible(
        byte[] extVal,
        X509Certificate2? signerCertificate,
        List<string>? diagnostics)
    {
        var r = new AsnReader(extVal, AsnEncodingRules.BER);
        AsnReader idp = r.ReadSequence();
        while (idp.HasData)
        {
            Asn1Tag tag = idp.PeekTag();
            if (tag.TagClass != TagClass.ContextSpecific)
            {
                _ = idp.ReadEncodedValue();
                continue;
            }

            switch (tag.TagValue)
            {
                case 0:
                    ReadOnlyMemory<byte> dpName = idp.ReadEncodedValue();
                    if (signerCertificate is null || !CertificateHasMatchingCrlDistributionPoint(signerCertificate, dpName.Span))
                    {
                        diagnostics?.Add("CRL IssuingDistributionPoint distributionPoint does not match signer certificate.");
                        return false;
                    }
                    break;
                case 1:
                    if (ReadContextBool(idp, tag) && (signerCertificate is null || IsCaCert(signerCertificate)))
                    {
                        diagnostics?.Add("CRL IssuingDistributionPoint onlyContainsUserCerts=TRUE excludes CA target.");
                        return false;
                    }
                    break;
                case 2:
                    if (ReadContextBool(idp, tag) && (signerCertificate is null || !IsCaCert(signerCertificate)))
                    {
                        diagnostics?.Add("CRL IssuingDistributionPoint onlyContainsCACerts=TRUE excludes end-entity signer certificate.");
                        return false;
                    }
                    break;
                case 3:
                    _ = idp.ReadEncodedValue();
                    diagnostics?.Add("CRL IssuingDistributionPoint onlySomeReasons restricts revocation reason scope.");
                    return false;
                case 4:
                    if (ReadContextBool(idp, tag))
                    {
                        diagnostics?.Add("CRL IssuingDistributionPoint indirectCRL=TRUE is not authoritative for direct issuer matching.");
                        return false;
                    }
                    break;
                case 5:
                    if (ReadContextBool(idp, tag))
                    {
                        diagnostics?.Add("CRL IssuingDistributionPoint onlyContainsAttributeCerts=TRUE does not cover X.509 PKC.");
                        return false;
                    }
                    break;
                default:
                    _ = idp.ReadEncodedValue();
                    break;
            }
        }

        return true;
    }

    private static bool ReadContextBool(AsnReader reader, Asn1Tag tag) =>
        tag.IsConstructed ? reader.ReadSequence(tag).ReadBoolean() : reader.ReadBoolean(tag);

    private static bool CertificateHasMatchingCrlDistributionPoint(X509Certificate2 cert, ReadOnlySpan<byte> expectedDpName)
    {
        foreach (X509Extension ext in cert.Extensions)
        {
            if (!string.Equals(ext.Oid?.Value, "2.5.29.31", StringComparison.Ordinal))
                continue;
            try
            {
                var r = new AsnReader(ext.RawData, AsnEncodingRules.BER);
                AsnReader seq = r.ReadSequence();
                while (seq.HasData)
                {
                    AsnReader dp = seq.ReadSequence();
                    if (dp.HasData && dp.PeekTag().TagClass == TagClass.ContextSpecific && dp.PeekTag().TagValue == 0)
                    {
                        if (dp.ReadEncodedValue().Span.SequenceEqual(expectedDpName))
                            return true;
                    }
                }
            }
            catch (AsnContentException)
            {
                return false;
            }
        }
        return false;
    }

    private static bool VerifyOcspResponderSignature(
        ReadOnlySpan<byte> tbsData,
        byte[] signatureBytes,
        string sigAlgOid,
        ReadOnlySpan<byte> sigAlgParams,
        byte[]? responderByName,
        byte[]? responderByKey,
        X509Certificate2? signerIssuerCert,
        IReadOnlyList<X509Certificate2>? trustedRootCertificates,
        List<X509Certificate2> extraPool,
        bool validateTrustChain,
        DateTime validationTimeUtc,
        List<string>? diagnostics)
    {
        foreach (X509Certificate2 cert in extraPool)
        {
            if (!MatchesResponderId(cert, responderByName, responderByKey))
                continue;

            bool isAuthorizedResponder;
            if (signerIssuerCert is not null &&
                cert.RawData.AsSpan().SequenceEqual(signerIssuerCert.RawData))
            {
                isAuthorizedResponder = !validateTrustChain ||
                    VerifyTrustedCertificateChain(cert, trustedRootCertificates, extraPool, validationTimeUtc);
            }
            else if (signerIssuerCert is null && IsCaCert(cert))
            {
                isAuthorizedResponder = !validateTrustChain ||
                    VerifyTrustedCertificateChain(cert, trustedRootCertificates, extraPool, validationTimeUtc);
            }
            else
            {
                isAuthorizedResponder = HasOcspSigningEkuAndValidIssuer(
                    cert, signerIssuerCert, trustedRootCertificates, extraPool, validateTrustChain, validationTimeUtc, diagnostics);
            }

            if (!isAuthorizedResponder)
                continue;

            if (VerifySignatureWithPublicKey(cert, tbsData, signatureBytes, sigAlgOid, sigAlgParams))
                return true;
        }

        return false;
    }

    private static X509Certificate2? FindTrustedSignerIssuer(
        X509Certificate2? signerCert,
        IReadOnlyList<X509Certificate2>? trustedRoots,
        List<X509Certificate2> extraPool,
        bool validateTrustChain,
        DateTime validationTimeUtc)
    {
        if (signerCert is null)
            return null;

        foreach (X509Certificate2 candidate in extraPool)
        {
            if (!candidate.SubjectName.RawData.AsSpan().SequenceEqual(signerCert.IssuerName.RawData))
                continue;
            if (!IsCaCert(candidate))
                continue;
            if (validateTrustChain && !VerifyTrustedCertificateChain(candidate, trustedRoots, extraPool, validationTimeUtc))
                continue;
            return candidate;
        }

        return null;
    }

    private static bool MatchesOcspCertIdIssuer(
        OcspSingleEntry entry,
        X509Certificate2 issuerCert,
        List<string>? diagnostics)
    {
        HashAlgorithmName? hashAlg = entry.HashAlgorithmOid switch
        {
            PdfCmsSignedDataBuilder.OidSha256 => HashAlgorithmName.SHA256,
            PdfCmsSignedDataBuilder.OidSha384 => HashAlgorithmName.SHA384,
            PdfCmsSignedDataBuilder.OidSha512 => HashAlgorithmName.SHA512,
            PdfCmsSignedDataBuilder.OidSha1 => HashAlgorithmName.SHA1,
            _ => null
        };
        if (hashAlg is null)
        {
            diagnostics?.Add($"Unsupported OCSP CertID hash algorithm OID '{entry.HashAlgorithmOid}'.");
            return false;
        }

        byte[] expectedNameHash = PdfCmsSignedDataBuilder.HashBytes(hashAlg.Value, issuerCert.SubjectName.RawData);
        byte[] expectedKeyHash = PdfCmsSignedDataBuilder.HashBytes(hashAlg.Value, issuerCert.PublicKey.EncodedKeyValue.RawData);
        if (!expectedNameHash.AsSpan().SequenceEqual(entry.IssuerNameHash) ||
            !expectedKeyHash.AsSpan().SequenceEqual(entry.IssuerKeyHash))
        {
            diagnostics?.Add("OCSP CertID issuerNameHash or issuerKeyHash does not match the signer's verified issuer certificate.");
            return false;
        }

        return true;
    }

    private static bool HasCrlSignCapability(X509Certificate2 cert)
    {
        foreach (X509Extension ext in cert.Extensions)
        {
            if (ext is X509KeyUsageExtension ku)
                return (ku.KeyUsages & X509KeyUsageFlags.CrlSign) != 0;
        }
        return IsCaCert(cert);
    }

    private static bool VerifyTrustedCertificateChain(
        X509Certificate2 cert,
        IReadOnlyList<X509Certificate2>? trustedRoots,
        IReadOnlyList<X509Certificate2> extraPool,
        DateTime validationTimeUtc)
    {
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
        chain.ChainPolicy.VerificationTime = validationTimeUtc;

        if (trustedRoots is { Count: > 0 })
        {
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            foreach (X509Certificate2 root in trustedRoots)
                chain.ChainPolicy.CustomTrustStore.Add(root);
        }
        else
        {
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.System;
        }

        foreach (X509Certificate2 extra in extraPool)
            chain.ChainPolicy.ExtraStore.Add(extra);

        return chain.Build(cert);
    }

    private static bool MatchesResponderId(X509Certificate2 cert, byte[]? responderByName, byte[]? responderByKey)
    {
        if (responderByName is not null)
            return cert.SubjectName.RawData.AsSpan().SequenceEqual(responderByName);

        if (responderByKey is not null)
        {
#pragma warning disable CA5350 // RFC 6960 §4.2.1 specifies SHA-1 of responder's public key bits for byKey KeyHash.
            byte[] keyHash = SHA1.HashData(cert.PublicKey.EncodedKeyValue.RawData);
#pragma warning restore CA5350
            if (keyHash.AsSpan().SequenceEqual(responderByKey))
                return true;

            foreach (X509Extension ext in cert.Extensions)
            {
                if (ext is X509SubjectKeyIdentifierExtension ski &&
                    ski.SubjectKeyIdentifierBytes.Span.SequenceEqual(responderByKey))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsCaCert(X509Certificate2 cert)
    {
        foreach (X509Extension ext in cert.Extensions)
        {
            if (ext is X509BasicConstraintsExtension bc && bc.CertificateAuthority)
                return true;
        }
        return false;
    }

    private static bool HasOcspSigningEkuAndValidIssuer(
        X509Certificate2 responderCert,
        X509Certificate2? signerIssuerCert,
        IReadOnlyList<X509Certificate2>? trustedRootCertificates,
        List<X509Certificate2> extraPool,
        bool validateTrustChain,
        DateTime validationTimeUtc,
        List<string>? diagnostics)
    {
        bool hasOcspEku = false;
        foreach (X509Extension ext in responderCert.Extensions)
        {
            if (ext is X509EnhancedKeyUsageExtension eku)
            {
                foreach (Oid oid in eku.EnhancedKeyUsages)
                {
                    if (string.Equals(oid.Value, OidOcspSigningEku, StringComparison.Ordinal))
                    {
                        hasOcspEku = true;
                        break;
                    }
                }
            }
        }

        if (!hasOcspEku)
        {
            diagnostics?.Add($"Delegated OCSP responder '{responderCert.Subject}' lacks id-kp-OCSPSigning EKU ({OidOcspSigningEku}).");
            return false;
        }

        // RFC 6960 §4.2.2.2: Authorized delegated OCSP responder MUST be directly issued by the CA that issued the signer certificate.
        if (signerIssuerCert is not null &&
            !responderCert.IssuerName.RawData.AsSpan().SequenceEqual(signerIssuerCert.SubjectName.RawData))
        {
            diagnostics?.Add($"Delegated OCSP responder '{responderCert.Subject}' was not issued by the signer's CA '{signerIssuerCert.Subject}'.");
            return false;
        }

        if (!validateTrustChain)
            return true;

        return VerifyTrustedCertificateChain(responderCert, trustedRootCertificates, extraPool, validationTimeUtc);
    }

    private static bool VerifySignatureWithPublicKey(
        X509Certificate2 cert,
        ReadOnlySpan<byte> data,
        ReadOnlySpan<byte> signature,
        string sigAlgOid,
        ReadOnlySpan<byte> sigAlgParams)
    {
        (HashAlgorithmName? hashAlg, bool usePss) = ResolveSignatureAlgorithm(sigAlgOid, sigAlgParams);
        if (hashAlg is null)
            return false;

        try
        {
            using RSA? rsa = cert.GetRSAPublicKey();
            if (rsa is not null)
            {
                RSASignaturePadding padding = usePss ? RSASignaturePadding.Pss : RSASignaturePadding.Pkcs1;
                return rsa.VerifyData(data, signature, hashAlg.Value, padding);
            }

            using ECDsa? ecdsa = cert.GetECDsaPublicKey();
            if (ecdsa is not null && !usePss)
            {
                return ecdsa.VerifyData(data, signature, hashAlg.Value, DSASignatureFormat.Rfc3279DerSequence);
            }
        }
        catch (CryptographicException)
        {
            return false;
        }

        return false;
    }

    private static (HashAlgorithmName? HashAlg, bool UsePss) ResolveSignatureAlgorithm(
        string sigAlgOid,
        ReadOnlySpan<byte> sigAlgParams) => sigAlgOid switch
    {
        PdfCmsSignedDataBuilder.OidSha256WithRsa or PdfCmsSignedDataBuilder.OidEcdsaWithSha256 => (HashAlgorithmName.SHA256, false),
        PdfCmsSignedDataBuilder.OidSha384WithRsa or PdfCmsSignedDataBuilder.OidEcdsaWithSha384 => (HashAlgorithmName.SHA384, false),
        PdfCmsSignedDataBuilder.OidSha512WithRsa or PdfCmsSignedDataBuilder.OidEcdsaWithSha512 => (HashAlgorithmName.SHA512, false),
        "1.2.840.113549.1.1.5" or "1.2.840.10045.4.1" => (HashAlgorithmName.SHA1, false),
        OidRsaPss => (ParseRsaPssHashAlgorithm(sigAlgParams), true),
        _ => (null, false)
    };

    private static HashAlgorithmName? ParseRsaPssHashAlgorithm(ReadOnlySpan<byte> paramsDer)
    {
        if (paramsDer.IsEmpty)
            return HashAlgorithmName.SHA1; // RFC 4055 default when omitted

        try
        {
            var reader = new AsnReader(paramsDer.ToArray(), AsnEncodingRules.BER);
            AsnReader seq = reader.ReadSequence();
            Asn1Tag hashTag = new(TagClass.ContextSpecific, 0, isConstructed: true);
            if (!seq.HasData || seq.PeekTag() != hashTag)
                return HashAlgorithmName.SHA1;

            AsnReader hashWrap = seq.ReadSequence(hashTag);
            AsnReader algId = hashWrap.ReadSequence();
            string hashOid = algId.ReadObjectIdentifier();
            return hashOid switch
            {
                PdfCmsSignedDataBuilder.OidSha256 => HashAlgorithmName.SHA256,
                PdfCmsSignedDataBuilder.OidSha384 => HashAlgorithmName.SHA384,
                PdfCmsSignedDataBuilder.OidSha512 => HashAlgorithmName.SHA512,
                PdfCmsSignedDataBuilder.OidSha1 => HashAlgorithmName.SHA1,
                _ => null
            };
        }
        catch (AsnContentException)
        {
            return null;
        }
    }

    private static DateTime ReadAsn1Time(AsnReader reader) =>
        reader.PeekTag() == Asn1Tag.UtcTime
            ? reader.ReadUtcTime().UtcDateTime
            : reader.ReadGeneralizedTime().UtcDateTime;

    private static bool TryParseSerialHex(string hex, out BigInteger serial)
    {
        serial = BigInteger.Zero;
        try
        {
            byte[] bytes = Convert.FromHexString(hex.Replace(" ", string.Empty, StringComparison.Ordinal).Replace(":", string.Empty, StringComparison.Ordinal));
            if (bytes.Length == 0) return false;
            serial = new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
