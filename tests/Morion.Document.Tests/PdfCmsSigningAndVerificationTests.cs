using System;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Signatures;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證純 BCL X.509 / RFC 5652 CMS 數位簽章與完整密碼學驗簽（RSA / ECDSA、SHA-256/384/512、PAdES B-B/B-T/B-LT/B-LTA 與竄改偵測）。
/// </summary>
[TestClass]
public sealed class PdfCmsSigningAndVerificationTests
{
    private static readonly DateTimeOffset CertNotBefore = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CertNotAfter = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTime FixedVerifyTimeUtc = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// 測試使用 RSA 憑證與預設 SHA-256 演算法簽署 PDF 後，驗簽應通過並判定為 PAdES B-B（Switch 分支：Sha256）。
    /// </summary>
    [TestMethod]
    public void Given_RsaCertificateAndSha256_When_SignAndVerifyPdf_Then_ReturnsValidPadesBB()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Test Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice RSA", root);
        byte[] unsignedPdf = CreateSamplePdf("RSA SHA-256 Contract");
        var signOpts = new PdfCertificateSignOptions
        {
            FieldName = "SigRsa256",
            HashAlgorithm = PdfSignatureHashAlgorithm.Sha256,
            SigningTimeUtc = FixedVerifyTimeUtc
        };
        var verifyOpts = CreateTrustOptions(root);

        // Act
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(unsignedPdf, signer, signOpts);
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signedPdf, verifyOpts);

        // Assert
        Assert.AreEqual(1, report.TotalSignatures);
        Assert.IsTrue(report.AllCryptographicallyValid);
        Assert.IsTrue(report.AllTrusted);
        Assert.AreEqual(PdfPadesLevel.PadesBB, report.HighestPadesLevel);
        Assert.IsTrue(report.Signatures[0].IsValid);
        Assert.AreEqual(PdfCmsSignedDataBuilder.OidSha256, report.Signatures[0].DigestAlgorithmOid);
    }

    /// <summary>
    /// 測試使用 RSA 憑證與 SHA-384 演算法簽署 PDF 後，驗簽應通過並回報 SHA-384 OID（Switch 分支：Sha384）。
    /// </summary>
    [TestMethod]
    public void Given_RsaCertificateAndSha384_When_SignAndVerifyPdf_Then_ReturnsValidSha384Signature()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Test Root 384");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice RSA 384", root);
        byte[] unsignedPdf = CreateSamplePdf("RSA SHA-384 Contract");
        var signOpts = new PdfCertificateSignOptions
        {
            FieldName = "SigRsa384",
            HashAlgorithm = PdfSignatureHashAlgorithm.Sha384,
            SigningTimeUtc = FixedVerifyTimeUtc
        };
        var verifyOpts = CreateTrustOptions(root);

        // Act
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(unsignedPdf, signer, signOpts);
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signedPdf, verifyOpts);

        // Assert
        Assert.IsTrue(report.AllTrusted);
        Assert.AreEqual(PdfCmsSignedDataBuilder.OidSha384, report.Signatures[0].DigestAlgorithmOid);
        Assert.AreEqual(PdfCmsSignedDataBuilder.OidSha384WithRsa, report.Signatures[0].SignatureAlgorithmOid);
    }

    /// <summary>
    /// 測試使用 RSA 憑證與 SHA-512 演算法簽署 PDF 後，驗簽應通過並回報 SHA-512 OID（Switch 分支：Sha512）。
    /// </summary>
    [TestMethod]
    public void Given_RsaCertificateAndSha512_When_SignAndVerifyPdf_Then_ReturnsValidSha512Signature()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Test Root 512");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice RSA 512", root);
        byte[] unsignedPdf = CreateSamplePdf("RSA SHA-512 Contract");
        var signOpts = new PdfCertificateSignOptions
        {
            FieldName = "SigRsa512",
            HashAlgorithm = PdfSignatureHashAlgorithm.Sha512,
            SigningTimeUtc = FixedVerifyTimeUtc
        };
        var verifyOpts = CreateTrustOptions(root);

        // Act
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(unsignedPdf, signer, signOpts);
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signedPdf, verifyOpts);

        // Assert
        Assert.IsTrue(report.AllTrusted);
        Assert.AreEqual(PdfCmsSignedDataBuilder.OidSha512, report.Signatures[0].DigestAlgorithmOid);
        Assert.AreEqual(PdfCmsSignedDataBuilder.OidSha512WithRsa, report.Signatures[0].SignatureAlgorithmOid);
    }

    /// <summary>
    /// 測試使用 ECDSA P-256 憑證簽署 PDF 後，DER 簽章應通過驗簽且無需額外參數。
    /// </summary>
    [TestMethod]
    public void Given_EcdsaP256Certificate_When_SignAndVerifyPdf_Then_ReturnsValidEcdsaSignature()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion EC Root");
        using X509Certificate2 signer = CreateEcdsaLeaf("CN=Bob ECDSA", root, ECCurve.NamedCurves.nistP256);
        byte[] unsignedPdf = CreateSamplePdf("ECDSA P-256 Contract");
        var verifyOpts = CreateTrustOptions(root);

        // Act
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(unsignedPdf, signer);
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signedPdf, verifyOpts);

        // Assert
        Assert.IsTrue(report.AllTrusted);
        Assert.AreEqual(PdfCmsSignedDataBuilder.OidEcdsaWithSha256, report.Signatures[0].SignatureAlgorithmOid);
        Assert.IsTrue(report.Signatures[0].CoversWholeDocument);
    }

    /// <summary>
    /// 測試停用 PAdES ESSCertIDv2 時，簽章等級應降階回報為傳統 BasicPkcs7（Switch 分支：BasicPkcs7）。
    /// </summary>
    [TestMethod]
    public void Given_EssCertIdV2Disabled_When_SignAndVerifyPdf_Then_ReportsBasicPkcs7Level()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Classic Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Classic Signer", root);
        byte[] unsignedPdf = CreateSamplePdf("Classic PKCS#7");
        var signOpts = new PdfCertificateSignOptions
        {
            IncludePadesEssCertIdV2 = false,
            SubFilter = "adbe.pkcs7.detached",
            SigningTimeUtc = FixedVerifyTimeUtc
        };
        var verifyOpts = CreateTrustOptions(root);

        // Act
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(unsignedPdf, signer, signOpts);
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signedPdf, verifyOpts);

        // Assert
        Assert.IsTrue(report.AllTrusted);
        Assert.AreEqual(PdfPadesLevel.BasicPkcs7, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試透過 TimestampTokenCallback 嵌入 RFC 3161 時間戳記時，驗簽應判定為 PAdES B-T（Switch 分支：PadesBT）。
    /// </summary>
    [TestMethod]
    public void Given_EmbeddedRfc3161Timestamp_When_SignAndVerifyPdf_Then_ReportsPadesBTLevel()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion TSA Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Signer", root);
        using X509Certificate2 tsaCert = CreateTsaLeaf("CN=Morion TSA", root);
        byte[] unsignedPdf = CreateSamplePdf("PAdES B-T Contract");
        var signOpts = new PdfCertificateSignOptions
        {
            SigningTimeUtc = FixedVerifyTimeUtc,
            TimestampTokenCallback = digest => PdfCmsSignedDataBuilder.BuildRfc3161TimeStampToken(
                digest, HashAlgorithmName.SHA256, tsaCert, FixedVerifyTimeUtc)
        };
        var verifyOpts = CreateTrustOptions(root);

        // Act
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(unsignedPdf, signer, signOpts);
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signedPdf, verifyOpts);

        // Assert
        Assert.IsTrue(report.AllTrusted);
        Assert.IsTrue(report.Signatures[0].IsTimestampValid);
        Assert.IsNotNull(report.Signatures[0].TimestampUtc);
        Assert.AreEqual(PdfPadesLevel.PadesBT, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試簽署後附加 /DSS (/Certs, /CRLs, /VRI) 與獨立 RFC 3161 /DocTimeStamp 後，驗簽應判定為 PAdES B-LTA（覆蓋 B-LT/B-LTA）。
    /// </summary>
    [TestMethod]
    public void Given_SignedPdfWithDssAndDocTimestamp_When_VerifyPdfSignatures_Then_ReportsPadesBLtaLevel()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion LTA Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice LTA", root);
        using X509Certificate2 tsaCert = CreateTsaLeaf("CN=Morion LTA TSA", root);
        byte[] crlDer = CreateSignedEmptyCrl(root);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(
            CreateSamplePdf("PAdES B-LTA Contract"),
            signer,
            new PdfCertificateSignOptions { SigningTimeUtc = FixedVerifyTimeUtc });

        byte[] sigCms = MorionDocument.ReadPdfSignatures(signedPdf)[0].SignatureContentsBytes;
        var ltv = new PdfLtvValidationData { SignatureBytesForVri = sigCms };
        ltv.Certificates.Add(signer.RawData);
        ltv.Certificates.Add(root.RawData);
        ltv.Crls.Add(crlDer);
        byte[] dssPdf = MorionDocument.AppendPdfLtvValidationData(signedPdf, ltv);
        byte[] ltaPdf = MorionDocument.AppendPdfDocumentTimestamp(
            dssPdf,
            new PdfDocumentTimestampOptions { PassSha256DigestToCallback = true, ReserveBytes = 8192, TimestampUtc = FixedVerifyTimeUtc },
            digest => PdfCmsSignedDataBuilder.BuildRfc3161TimeStampToken(
                digest, HashAlgorithmName.SHA256, tsaCert, FixedVerifyTimeUtc));
        var verifyOpts = CreateTrustOptions(root);

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(ltaPdf, verifyOpts);

        // Assert
        Assert.AreEqual(2, report.TotalSignatures);
        Assert.IsTrue(report.AllTrusted);
        Assert.AreEqual(PdfPadesLevel.PadesBLta, report.HighestPadesLevel);
        Assert.IsTrue(report.Signatures[0].HasSubsequentIncrementalUpdates);
        Assert.IsTrue(report.Signatures[1].IsDocumentTimestamp);
        Assert.IsTrue(report.Signatures[1].CoversWholeDocument);
    }

    /// <summary>
    /// 測試附加完整 /DSS (/Certs, /CRLs, /VRI) 且具備內嵌 RFC 3161 時間戳（無 /DocTimeStamp）時，驗簽應判定為 PAdES B-LT（Switch 分支：PadesBLt）。
    /// </summary>
    [TestMethod]
    public void Given_SignedPdfWithDssOnly_When_VerifyPdfSignatures_Then_ReportsPadesBLtLevel()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion LT Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice LT", root);
        using X509Certificate2 tsaCert = CreateTsaLeaf("CN=Morion LT TSA", root);
        byte[] crlDer = CreateSignedEmptyCrl(root);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(
            CreateSamplePdf("PAdES B-LT Contract"),
            signer,
            new PdfCertificateSignOptions
            {
                SigningTimeUtc = FixedVerifyTimeUtc,
                TimestampTokenCallback = digest => PdfCmsSignedDataBuilder.BuildRfc3161TimeStampToken(
                    digest, HashAlgorithmName.SHA256, tsaCert, FixedVerifyTimeUtc)
            });

        byte[] sigCms = MorionDocument.ReadPdfSignatures(signedPdf)[0].SignatureContentsBytes;
        var ltv = new PdfLtvValidationData { SignatureBytesForVri = sigCms };
        ltv.Certificates.Add(signer.RawData);
        ltv.Certificates.Add(root.RawData);
        ltv.Crls.Add(crlDer);
        byte[] ltPdf = MorionDocument.AppendPdfLtvValidationData(signedPdf, ltv);
        var verifyOpts = CreateTrustOptions(root);

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(ltPdf, verifyOpts);

        // Assert
        Assert.IsTrue(report.AllTrusted);
        Assert.AreEqual(PdfPadesLevel.PadesBLt, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試簽署後若 PDF 已簽章內容遭到竄改，驗簽應明確偵測摘要不符並回傳驗證失敗（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_TamperedSignedPdfBody_When_VerifyPdfSignatures_Then_DigestCheckFails()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Tamper Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Tamper", root);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(CreateSamplePdf("Tamper Target"), signer);
        byte[] tampered = (byte[])signedPdf.Clone();
        tampered[12] ^= 0x01; // Flip 1 bit inside signed ByteRange[0]
        var verifyOpts = CreateTrustOptions(root);

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(tampered, verifyOpts);

        // Assert
        Assert.IsFalse(report.AllCryptographicallyValid);
        Assert.IsFalse(report.AllTrusted);
        Assert.IsFalse(report.Signatures[0].IsDigestValid);
        Assert.IsFalse(report.Signatures[0].IsValid);
        Assert.AreEqual(PdfPadesLevel.None, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試簽署後使用未受信任的根憑證進行驗簽時，密碼學應通過但信任鏈應失敗（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_UntrustedRootCertificate_When_VerifyPdfSignatures_Then_ChainValidationFails()
    {
        // Arrange
        using X509Certificate2 signerRoot = CreateRootCa("CN=Signer Root");
        using X509Certificate2 otherRoot = CreateRootCa("CN=Other Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Untrusted", signerRoot);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(CreateSamplePdf("Untrusted Chain"), signer);
        var verifyOpts = CreateTrustOptions(otherRoot);

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signedPdf, verifyOpts);

        // Assert
        Assert.IsTrue(report.AllCryptographicallyValid);
        Assert.IsFalse(report.AllTrusted);
        Assert.IsFalse(report.Signatures[0].IsCertificateChainValid);
        Assert.IsFalse(report.Signatures[0].IsValid);
    }

    /// <summary>
    /// 測試未簽署之 PDF 進行驗簽時，應回傳零筆簽章且驗證旗標為 false（邊界測試）。
    /// </summary>
    [TestMethod]
    public void Given_UnsignedPdf_When_VerifyPdfSignatures_Then_ReturnsZeroSignaturesReport()
    {
        // Arrange
        byte[] unsignedPdf = CreateSamplePdf("Unsigned Document");

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(unsignedPdf);

        // Assert
        Assert.AreEqual(0, report.TotalSignatures);
        Assert.IsFalse(report.AllCryptographicallyValid);
        Assert.IsFalse(report.AllTrusted);
        Assert.AreEqual(PdfPadesLevel.None, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試傳入不含私鑰的公開憑證進行簽章時，應拋出 InvalidOperationException（反面例外測試）。
    /// </summary>
    [TestMethod]
    public void Given_PublicOnlyCertificateWithoutPrivateKey_When_SignPdfWithCertificate_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion PubOnly Root");
        using X509Certificate2 fullCert = CreateRsaLeaf("CN=Alice PubOnly", root);
        using X509Certificate2 publicOnly = X509CertificateLoader.LoadCertificate(fullCert.RawData);
        byte[] unsignedPdf = CreateSamplePdf("No Private Key");

        // Act
        Action act = () => MorionDocument.SignPdfWithCertificate(unsignedPdf, publicOnly);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>
    /// 測試非同步簽章呼叫在傳入已取消之 CancellationToken 時，應回傳已取消工作（Async 取消測試）。
    /// </summary>
    [TestMethod]
    public async Task Given_CanceledToken_When_SignPdfWithCertificateAsync_Then_ThrowsTaskCanceledException()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Async Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Async", root);
        byte[] unsignedPdf = CreateSamplePdf("Async Cancel");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await MorionDocument.SignPdfWithCertificateAsync(unsignedPdf, signer, cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(act);
    }

    private static byte[] CreateSamplePdf(string body) =>
        MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title(body).Author("Morion Test"))
            .AddParagraph(body)
            .ToBytes();

    private static PdfSignatureVerificationOptions CreateTrustOptions(X509Certificate2 trustedRoot) => new()
    {
        TrustedRootCertificates = [trustedRoot],
        RevocationMode = X509RevocationMode.NoCheck,
        VerificationTimeUtc = FixedVerifyTimeUtc,
        ValidateCertificateChain = true
    };

    private static X509Certificate2 CreateRootCa(string subjectName)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        return req.CreateSelfSigned(CertNotBefore, CertNotAfter);
    }

    private static X509Certificate2 CreateRsaLeaf(string subjectName, X509Certificate2 issuer)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        byte[] serial = [0x10, 0x20, 0x30, (byte)(subjectName.Length + 1)];
        using X509Certificate2 pub = req.Create(issuer, CertNotBefore, CertNotAfter, serial);
        return pub.CopyWithPrivateKey(rsa);
    }

    private static X509Certificate2 CreateEcdsaLeaf(string subjectName, X509Certificate2 issuer, ECCurve curve)
    {
        using var ecdsa = ECDsa.Create(curve);
        var req = new CertificateRequest(subjectName, ecdsa, HashAlgorithmName.SHA256);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        byte[] serial = [0x22, 0x33, 0x44, (byte)(subjectName.Length + 1)];
        using RSA issuerRsa = issuer.GetRSAPrivateKey()!;
        X509SignatureGenerator sigGen = X509SignatureGenerator.CreateForRSA(issuerRsa, RSASignaturePadding.Pkcs1);
        using X509Certificate2 pub = req.Create(issuer.SubjectName, sigGen, CertNotBefore, CertNotAfter, serial);
        return pub.CopyWithPrivateKey(ecdsa);
    }

    private static X509Certificate2 CreateTsaLeaf(string subjectName, X509Certificate2 issuer)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.8")], critical: true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        byte[] serial = [0x55, 0x66, 0x77, (byte)(subjectName.Length + 1)];
        using X509Certificate2 pub = req.Create(issuer, CertNotBefore, CertNotAfter, serial);
        return pub.CopyWithPrivateKey(rsa);
    }

    private static byte[] CreateSignedEmptyCrl(X509Certificate2 issuer)
    {
        var crlBuilder = new CertificateRevocationListBuilder();
        return crlBuilder.Build(
            issuer,
            crlNumber: new System.Numerics.BigInteger(1),
            nextUpdate: CertNotAfter,
            hashAlgorithm: HashAlgorithmName.SHA256,
            rsaSignaturePadding: RSASignaturePadding.Pkcs1,
            thisUpdate: CertNotBefore);
    }
}
