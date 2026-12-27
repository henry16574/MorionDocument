using System;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Morion.Document.Pdf.Signatures;

/// <summary>
/// Pure-BCL ASN.1 DER builder for RFC 5652 Detached CMS / PKCS#7 <c>SignedData</c>
/// (supporting RSA PKCS#1 v1.5 and ECDSA, SHA-256/384/512, PAdES <c>id-aa-signingCertificateV2</c>,
/// and embedded RFC 3161 <c>id-aa-signatureTimeStampToken</c>).
/// </summary>
internal static class PdfCmsSignedDataBuilder
{
    internal const string OidIdData = "1.2.840.113549.1.7.1";
    internal const string OidIdSignedData = "1.2.840.113549.1.7.2";
    internal const string OidSha256 = "2.16.840.1.101.3.4.2.1";
    internal const string OidSha384 = "2.16.840.1.101.3.4.2.2";
    internal const string OidSha512 = "2.16.840.1.101.3.4.2.3";
    internal const string OidSha1 = "1.3.14.3.2.26";
    internal const string OidRsaEncryption = "1.2.840.113549.1.1.1";
    internal const string OidSha256WithRsa = "1.2.840.113549.1.1.11";
    internal const string OidSha384WithRsa = "1.2.840.113549.1.1.12";
    internal const string OidSha512WithRsa = "1.2.840.113549.1.1.13";
    internal const string OidEcdsaWithSha256 = "1.2.840.10045.4.3.2";
    internal const string OidEcdsaWithSha384 = "1.2.840.10045.4.3.3";
    internal const string OidEcdsaWithSha512 = "1.2.840.10045.4.3.4";
    internal const string OidContentType = "1.2.840.113549.1.9.3";
    internal const string OidMessageDigest = "1.2.840.113549.1.9.4";
    internal const string OidSigningTime = "1.2.840.113549.1.9.5";
    internal const string OidSigningCertificateV2 = "1.2.840.113549.1.9.16.2.47";
    internal const string OidSignatureTimeStampToken = "1.2.840.113549.1.9.16.2.14";
    internal const string OidTstInfo = "1.2.840.113549.1.9.16.1.4";

    public static byte[] BuildDetachedSignedData(
        byte[] contentBytes,
        X509Certificate2 certificate,
        PdfCertificateSignOptions options)
    {
        ArgumentNullException.ThrowIfNull(contentBytes);
        ArgumentNullException.ThrowIfNull(certificate);
        ArgumentNullException.ThrowIfNull(options);

        if (!certificate.HasPrivateKey)
            throw new InvalidOperationException("Signing certificate must contain an accessible private key.");

        (HashAlgorithmName hashAlg, string digestOid) = ResolveHashAlgorithm(options.HashAlgorithm);
        byte[] contentDigest = HashBytes(hashAlg, contentBytes);
        DateTime signingTimeUtc = (options.SigningTimeUtc ?? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).ToUniversalTime();

        return BuildCmsSignedDataCore(
            encapContentTypeOid: OidIdData,
            encapContentBytes: null,
            contentDigest: contentDigest,
            hashAlg: hashAlg,
            digestOid: digestOid,
            signingTimeUtc: signingTimeUtc,
            includeEssCertIdV2: options.IncludePadesEssCertIdV2,
            certificate: certificate,
            additionalCertificates: options.AdditionalCertificates,
            timestampCallback: options.TimestampTokenCallback,
            cmsVersion: 1);
    }

    public static byte[] BuildRfc3161TimeStampToken(
        byte[] messageDigest,
        HashAlgorithmName hashAlgorithm,
        X509Certificate2 tsaCertificate,
        DateTime genTimeUtc,
        IReadOnlyList<X509Certificate2>? additionalCertificates = null,
        string? policyOid = null,
        BigInteger? serialNumber = null)
    {
        ArgumentNullException.ThrowIfNull(messageDigest);
        ArgumentNullException.ThrowIfNull(tsaCertificate);
        if (!tsaCertificate.HasPrivateKey)
            throw new InvalidOperationException("TSA certificate must contain an accessible private key.");

        string digestOid = hashAlgorithm == HashAlgorithmName.SHA384 ? OidSha384
            : hashAlgorithm == HashAlgorithmName.SHA512 ? OidSha512
            : OidSha256;

        BigInteger effectiveSerial;
        if (serialNumber.HasValue && serialNumber.Value > BigInteger.Zero)
        {
            effectiveSerial = serialNumber.Value;
        }
        else
        {
            Span<byte> randBytes = stackalloc byte[16];
            RandomNumberGenerator.Fill(randBytes);
            randBytes[^1] &= 0x7F; // Ensure positive unsigned integer
            if (randBytes.IndexOfAnyExcept((byte)0) < 0) randBytes[0] = 1;
            effectiveSerial = new BigInteger(randBytes, isUnsigned: true, isBigEndian: false);
        }

        DateTime utc = genTimeUtc.ToUniversalTime();
        var tstWriter = new AsnWriter(AsnEncodingRules.DER);
        using (tstWriter.PushSequence())
        {
            tstWriter.WriteInteger(1); // TSTInfo version
            tstWriter.WriteObjectIdentifier(string.IsNullOrWhiteSpace(policyOid) ? "1.2.3.4.1" : policyOid.Trim());
            using (tstWriter.PushSequence()) // messageImprint
            {
                WriteAlgorithmIdentifier(tstWriter, digestOid, writeNullParams: true);
                tstWriter.WriteOctetString(messageDigest);
            }
            tstWriter.WriteInteger(effectiveSerial);
            tstWriter.WriteGeneralizedTime(utc, omitFractionalSeconds: true);
        }

        byte[] tstInfoBytes = tstWriter.Encode();
        byte[] tstDigest = HashBytes(hashAlgorithm, tstInfoBytes);

        return BuildCmsSignedDataCore(
            encapContentTypeOid: OidTstInfo,
            encapContentBytes: tstInfoBytes,
            contentDigest: tstDigest,
            hashAlg: hashAlgorithm,
            digestOid: digestOid,
            signingTimeUtc: utc,
            includeEssCertIdV2: true,
            certificate: tsaCertificate,
            additionalCertificates: additionalCertificates,
            timestampCallback: null,
            cmsVersion: 3);
    }

    private static byte[] BuildCmsSignedDataCore(
        string encapContentTypeOid,
        byte[]? encapContentBytes,
        byte[] contentDigest,
        HashAlgorithmName hashAlg,
        string digestOid,
        DateTime signingTimeUtc,
        bool includeEssCertIdV2,
        X509Certificate2 certificate,
        IReadOnlyList<X509Certificate2>? additionalCertificates,
        Func<byte[], byte[]>? timestampCallback,
        int cmsVersion)
    {
        byte[] signedAttrsSet = BuildSignedAttributesSetDer(
            encapContentTypeOid, contentDigest, signingTimeUtc, includeEssCertIdV2, certificate);

        (byte[] signatureBytes, string sigAlgOid, bool writeNullParamsForSigAlg) =
            SignBytes(signedAttrsSet, certificate, hashAlg);

        byte[]? timeStampToken = null;
        if (timestampCallback is not null)
        {
            byte[] sigDigest = HashBytes(hashAlg, signatureBytes);
            timeStampToken = timestampCallback(sigDigest);
            if (timeStampToken is { Length: 0 })
                timeStampToken = null;
        }

        byte[] signedAttrsTagged = (byte[])signedAttrsSet.Clone();
        signedAttrsTagged[0] = 0xA0; // [0] IMPLICIT SignedAttributes

        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence()) // ContentInfo
        {
            writer.WriteObjectIdentifier(OidIdSignedData);
            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
            {
                using (writer.PushSequence()) // SignedData
                {
                    writer.WriteInteger(cmsVersion);

                    using (writer.PushSetOf()) // digestAlgorithms
                    {
                        WriteAlgorithmIdentifier(writer, digestOid, writeNullParams: true);
                    }

                    using (writer.PushSequence()) // encapContentInfo
                    {
                        writer.WriteObjectIdentifier(encapContentTypeOid);
                        if (encapContentBytes is not null)
                        {
                            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
                            {
                                writer.WriteOctetString(encapContentBytes);
                            }
                        }
                    }

                    // certificates [0] IMPLICIT CertificateSet
                    var uniqueCerts = CollectUniqueCertificates(certificate, additionalCertificates);
                    if (uniqueCerts.Count > 0)
                    {
                        using (writer.PushSetOf(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
                        {
                            foreach (X509Certificate2 cert in uniqueCerts)
                                writer.WriteEncodedValue(cert.RawData);
                        }
                    }

                    using (writer.PushSetOf()) // signerInfos
                    {
                        using (writer.PushSequence()) // SignerInfo
                        {
                            writer.WriteInteger(1); // version = 1 (IssuerAndSerialNumber)
                            using (writer.PushSequence()) // IssuerAndSerialNumber
                            {
                                writer.WriteEncodedValue(certificate.IssuerName.RawData);
                                var serial = new BigInteger(certificate.GetSerialNumber(), isUnsigned: true, isBigEndian: false);
                                writer.WriteInteger(serial);
                            }

                            WriteAlgorithmIdentifier(writer, digestOid, writeNullParams: true);
                            writer.WriteEncodedValue(signedAttrsTagged);
                            WriteAlgorithmIdentifier(writer, sigAlgOid, writeNullParamsForSigAlg);
                            writer.WriteOctetString(signatureBytes);

                            if (timeStampToken is { Length: > 0 })
                            {
                                using (writer.PushSetOf(new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true)))
                                {
                                    using (writer.PushSequence())
                                    {
                                        writer.WriteObjectIdentifier(OidSignatureTimeStampToken);
                                        using (writer.PushSetOf())
                                        {
                                            writer.WriteEncodedValue(timeStampToken);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        return writer.Encode();
    }

    private static byte[] BuildSignedAttributesSetDer(
        string contentTypeOid,
        byte[] messageDigest,
        DateTime signingTimeUtc,
        bool includeEssCertIdV2,
        X509Certificate2 certificate)
    {
        var attrWriter = new AsnWriter(AsnEncodingRules.DER);
        using (attrWriter.PushSetOf())
        {
            using (attrWriter.PushSequence())
            {
                attrWriter.WriteObjectIdentifier(OidContentType);
                using (attrWriter.PushSetOf())
                    attrWriter.WriteObjectIdentifier(contentTypeOid);
            }

            using (attrWriter.PushSequence())
            {
                attrWriter.WriteObjectIdentifier(OidMessageDigest);
                using (attrWriter.PushSetOf())
                    attrWriter.WriteOctetString(messageDigest);
            }

            using (attrWriter.PushSequence())
            {
                attrWriter.WriteObjectIdentifier(OidSigningTime);
                using (attrWriter.PushSetOf())
                {
                    if (signingTimeUtc.Year is >= 1950 and <= 2049)
                        attrWriter.WriteUtcTime(signingTimeUtc);
                    else
                        attrWriter.WriteGeneralizedTime(signingTimeUtc, omitFractionalSeconds: true);
                }
            }

            if (includeEssCertIdV2)
            {
                byte[] certSha256 = SHA256.HashData(certificate.RawData);
                var serial = new BigInteger(certificate.GetSerialNumber(), isUnsigned: true, isBigEndian: false);
                using (attrWriter.PushSequence())
                {
                    attrWriter.WriteObjectIdentifier(OidSigningCertificateV2);
                    using (attrWriter.PushSetOf())
                    {
                        using (attrWriter.PushSequence()) // SigningCertificateV2
                        {
                            using (attrWriter.PushSequence()) // certs SEQUENCE OF ESSCertIDv2
                            {
                                using (attrWriter.PushSequence()) // ESSCertIDv2
                                {
                                    attrWriter.WriteOctetString(certSha256);
                                    using (attrWriter.PushSequence()) // IssuerSerial
                                    {
                                        using (attrWriter.PushSequence()) // GeneralNames
                                        {
                                            using (attrWriter.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 4, isConstructed: true)))
                                            {
                                                attrWriter.WriteEncodedValue(certificate.IssuerName.RawData);
                                            }
                                        }
                                        attrWriter.WriteInteger(serial);
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        return attrWriter.Encode();
    }

    private static (byte[] Signature, string SigAlgOid, bool WriteNullParams) SignBytes(
        byte[] data,
        X509Certificate2 cert,
        HashAlgorithmName hashAlg)
    {
        using RSA? rsa = cert.GetRSAPrivateKey();
        if (rsa is not null)
        {
            byte[] sig = rsa.SignData(data, hashAlg, RSASignaturePadding.Pkcs1);
            string oid = hashAlg == HashAlgorithmName.SHA384 ? OidSha384WithRsa
                : hashAlg == HashAlgorithmName.SHA512 ? OidSha512WithRsa
                : OidSha256WithRsa;
            return (sig, oid, true);
        }

        using ECDsa? ecdsa = cert.GetECDsaPrivateKey();
        if (ecdsa is not null)
        {
            byte[] sig = ecdsa.SignData(data, hashAlg, DSASignatureFormat.Rfc3279DerSequence);
            string oid = hashAlg == HashAlgorithmName.SHA384 ? OidEcdsaWithSha384
                : hashAlg == HashAlgorithmName.SHA512 ? OidEcdsaWithSha512
                : OidEcdsaWithSha256;
            return (sig, oid, false);
        }

        throw new NotSupportedException("Only RSA and ECDSA signing certificates are supported.");
    }

    private static List<X509Certificate2> CollectUniqueCertificates(
        X509Certificate2 primary,
        IReadOnlyList<X509Certificate2>? additional)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<X509Certificate2> { primary };
        seen.Add(primary.Thumbprint);

        if (additional is not null)
        {
            foreach (X509Certificate2 c in additional)
            {
                if (c is not null && seen.Add(c.Thumbprint))
                    list.Add(c);
            }
        }

        return list;
    }

    private static void WriteAlgorithmIdentifier(AsnWriter writer, string oid, bool writeNullParams)
    {
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(oid);
            if (writeNullParams)
                writer.WriteNull();
        }
    }

    internal static (HashAlgorithmName HashAlg, string Oid) ResolveHashAlgorithm(PdfSignatureHashAlgorithm alg) => alg switch
    {
        PdfSignatureHashAlgorithm.Sha384 => (HashAlgorithmName.SHA384, OidSha384),
        PdfSignatureHashAlgorithm.Sha512 => (HashAlgorithmName.SHA512, OidSha512),
        _ => (HashAlgorithmName.SHA256, OidSha256)
    };

    internal static byte[] HashBytes(HashAlgorithmName hashAlg, byte[] data)
    {
        if (hashAlg == HashAlgorithmName.SHA384) return SHA384.HashData(data);
        if (hashAlg == HashAlgorithmName.SHA512) return SHA512.HashData(data);
        if (hashAlg == HashAlgorithmName.SHA256) return SHA256.HashData(data);
#pragma warning disable CA5350 // Legacy SHA-1 verification compatibility for third-party PDFs
        if (hashAlg == HashAlgorithmName.SHA1) return SHA1.HashData(data);
#pragma warning restore CA5350
        throw new NotSupportedException($"Unsupported hash algorithm '{hashAlg.Name}'.");
    }
}
