using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Signatures;
using Morion.Document.Pdf.Xfa;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 第二輪 Core 與 PDF 深度稽核（Slice 1：安全、簽章、加密、剖析、去識別化、BiDi、字型與 XFA）回歸測試，
/// 驗證 #224 中 19 項已確認缺陷（#1, #2, #6, #7, #8, #9, #10, #11, #12, #13, #14, #17, #18, #40, #41, #44, #45, #46, #53）。
/// </summary>
[TestClass]
public sealed partial class PdfSecurityAndReaderSemanticsTests
{
    private static readonly byte[] Minimal1x1Jpeg =
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x04, 0x00, 0x00,
        0xFF, 0xC0, 0x00, 0x0B, 0x08,
        0x00, 0x01, 0x00, 0x01,
        0x03, 0x01, 0x11, 0x00,
        0xFF, 0xD9
    ];

    /// <summary>
    /// 驗證分離式 PDF 簽章 CMS 若夾帶 <c>encapContentInfo.eContent</c> 且省略 <c>signedAttrs</c> 對假載荷簽署時，
    /// 雜湊與簽章驗證必須拒絕而非錯將嵌入內容當成已簽署 PDF 位元組（#224 #1）。
    /// </summary>
    [TestMethod]
    public void Given_DetachedCmsWithEmbeddedEContentAndNoSignedAttrs_When_VerifyCms_Then_RejectsDigestAndSignature()
    {
        // Arrange
        using RSA rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=EmbeddedPayloadSigner", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        byte[] trustedPayload = Encoding.ASCII.GetBytes("TRUSTED_EMBEDDED_PAYLOAD");
        byte[] forgedPdfBytes = Encoding.ASCII.GetBytes("FORGED_PDF_DOCUMENT_CONTENT");
        byte[] craftedCms = BuildEmbeddedEContentCmsWithoutSignedAttrs(trustedPayload, rsa, cert);
        var options = new PdfSignatureVerificationOptions { ValidateCertificateChain = false };

        // Act
        PdfCmsVerificationOutcome outcome = PdfCmsSignedDataVerifier.VerifyCms(
            craftedCms, forgedPdfBytes, isDocumentTimestamp: false, options);

        // Assert
        Assert.IsFalse(outcome.IsDigestValid);
        Assert.IsFalse(outcome.IsCryptographicallyValid);
    }

    /// <summary>
    /// 驗證當憑證已被撤銷且攻擊者偽造早於 CRL <c>thisUpdate</c> 之簽署時間時，
    /// 撤銷驗證器不得因 <c>validationTime &lt; thisUpdate</c> 而跳過檢查，必須判定為 <see cref="PdfRevocationStatus.Revoked"/>（#224 #2）。
    /// </summary>
    [TestMethod]
    public void Given_RevokedCertWithBackdatedTimeBeforeCrlThisUpdate_When_EvaluateRevocation_Then_ReturnsRevoked()
    {
        // Arrange
        DateTime now = new(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        using RSA caRsa = RSA.Create(2048);
        using RSA leafRsa = RSA.Create(2048);
        using X509Certificate2 caCert = CreateCaCertificate(caRsa, now.AddYears(-1), now.AddYears(5));
        using X509Certificate2 leafCert = CreateLeafCertificate(leafRsa, caCert, now.AddDays(-30), now.AddYears(1));
        byte[] crlDer = BuildSignedCrl(
            caCert,
            thisUpdate: now.AddDays(5),
            nextUpdate: now.AddDays(35),
            revokedSerial: leafCert.GetSerialNumber(),
            revocationTime: now.AddDays(-10));
        var diagnostics = new List<string>();

        // Act
        PdfRevocationStatus status = PdfRevocationValidator.EvaluateRevocation(
            leafCert.SerialNumber,
            leafCert,
            ocspResponses: [],
            crls: [crlDer],
            trustedRootCertificates: [caCert],
            untrustedExtraCertificates: [caCert],
            validateTrustChain: true,
            validationTimeUtc: now,
            hasVerifiedTimestamp: true,
            diagnostics: diagnostics);

        // Assert
        Assert.AreEqual(PdfRevocationStatus.Revoked, status);
    }

    /// <summary>
    /// 驗證有效 PAdES LTV 情境下，當 CRL 發行時間（<c>thisUpdate</c>）晚於歷史驗證時間且憑證未遭撤銷時，
    /// 撤銷驗證器必須正確判定為 <see cref="PdfRevocationStatus.Good"/>（#224 #2 正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_ValidCertWithPostSigningLtvCrl_When_EvaluateRevocation_Then_ReturnsGood()
    {
        // Arrange
        DateTime poeTime = new(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        using RSA caRsa = RSA.Create(2048);
        using RSA leafRsa = RSA.Create(2048);
        using X509Certificate2 caCert = CreateCaCertificate(caRsa, poeTime.AddYears(-1), poeTime.AddYears(5));
        using X509Certificate2 leafCert = CreateLeafCertificate(leafRsa, caCert, poeTime.AddDays(-30), poeTime.AddYears(1));
        byte[] crlDer = BuildSignedCrl(
            caCert,
            thisUpdate: poeTime.AddDays(5),
            nextUpdate: poeTime.AddDays(35),
            revokedSerial: null,
            revocationTime: null);
        var diagnostics = new List<string>();

        // Act
        PdfRevocationStatus status = PdfRevocationValidator.EvaluateRevocation(
            leafCert.SerialNumber,
            leafCert,
            ocspResponses: [],
            crls: [crlDer],
            trustedRootCertificates: [caCert],
            untrustedExtraCertificates: [caCert],
            validateTrustChain: true,
            validationTimeUtc: poeTime,
            hasVerifiedTimestamp: true,
            diagnostics: diagnostics);

        // Assert
        Assert.AreEqual(PdfRevocationStatus.Good, status);
    }

    /// <summary>
    /// 驗證無受信任時間戳之簽章若偽造回溯 <c>SigningTimeUtc</c> 早於撤銷日，
    /// <see cref="PdfSignatureVerifier.Verify"/> 不得採信未驗證之 <c>SigningTimeUtc</c>，必須依驗證時間檢出已撤銷憑證（#224 #2）。
    /// </summary>
    [TestMethod]
    public void Given_SignatureWithBackdatedUntrustedSigningTime_When_VerifyWithCrl_Then_RejectsRevokedSignature()
    {
        // Arrange
        DateTime baseTime = new(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        using RSA caRsa = RSA.Create(2048);
        using RSA leafRsa = RSA.Create(2048);
        using X509Certificate2 caCert = CreateCaCertificate(caRsa, baseTime.AddYears(-1), baseTime.AddYears(5));
        using X509Certificate2 leafCert = CreateLeafCertificate(leafRsa, caCert, baseTime.AddDays(-30), baseTime.AddYears(1));
        byte[] basePdf = MorionPdf.Create().AddParagraph("Signed Contract").ToBytes();
        byte[] signedPdf = PdfSignatureVerifier.SignWithCertificate(basePdf, leafCert, new PdfCertificateSignOptions
        {
            SigningTimeUtc = baseTime.AddDays(-20),
            AdditionalCertificates = [caCert]
        });
        byte[] crlDer = BuildSignedCrl(
            caCert,
            thisUpdate: baseTime,
            nextUpdate: baseTime.AddDays(30),
            revokedSerial: leafCert.GetSerialNumber(),
            revocationTime: baseTime.AddDays(-5));
        var dssData = new PdfLtvValidationData();
        dssData.Certificates.Add(caCert.RawData);
        dssData.Crls.Add(crlDer);
        byte[] ltvPdf = PdfLtvSignatureWriter.AppendDss(signedPdf, dssData);
        var verifyOpts = new PdfSignatureVerificationOptions
        {
            TrustedRootCertificates = [caCert],
            VerificationTimeUtc = baseTime.AddDays(1),
            RevocationMode = X509RevocationMode.Offline
        };

        // Act
        PdfDocumentSignatureVerificationReport report = PdfSignatureVerifier.Verify(ltvPdf, verifyOpts);

        // Assert
        Assert.AreEqual(1, report.TotalSignatures);
        Assert.IsFalse(report.Signatures[0].IsValid);
    }

    /// <summary>
    /// 驗證 <see cref="MorionPdf.SavePagesAsSvg"/> 傳入含路徑遍歷字元之檔名前綴時，應立即拋出 <see cref="ArgumentException"/>（#224 #6 反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_PathTraversalFileNamePrefix_When_SavePagesAsSvg_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] pdfBytes = MorionPdf.Create().AddParagraph("SVG Export Security").ToBytes();
        string tempDir = Path.Combine(Path.GetTempPath(), "MorionSvgSecNeg_" + Guid.NewGuid().ToString("N"));

        // Act
        Action act = () => MorionPdf.SavePagesAsSvg(pdfBytes, tempDir, fileNamePrefix: "../../evil");

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 驗證 <see cref="MorionPdf.SavePagesAsSvg"/> 傳入合法檔名前綴時，應於目標目錄內正確產出 SVG 檔案（#224 #6 正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_ValidFileNamePrefix_When_SavePagesAsSvg_Then_WritesFilesInsideOutputDirectory()
    {
        // Arrange
        byte[] pdfBytes = MorionPdf.Create().AddParagraph("SVG Export Valid").ToBytes();
        string tempDir = Path.Combine(Path.GetTempPath(), "MorionSvgSecPos_" + Guid.NewGuid().ToString("N"));
        try
        {
            // Act
            IReadOnlyList<string> paths = MorionPdf.SavePagesAsSvg(pdfBytes, tempDir, fileNamePrefix: "report");

            // Assert
            Assert.AreEqual(1, paths.Count);
            Assert.IsTrue(File.Exists(paths[0]));
            Assert.IsTrue(Path.GetFullPath(paths[0]).StartsWith(Path.GetFullPath(tempDir), StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 驗證簽署後之增量更新若僅替換既註解參考之間接 <c>/AP</c> 外觀串流物件而不異動註解字典本身，
    /// <see cref="PdfSignatureVerifier.Verify"/> 必須偵測到深層物件竄改並判為無效（#224 #7）。
    /// </summary>
    [TestMethod]
    public void Given_PostSignatureIncrementalUpdateReplacingIndirectApStream_When_Verify_Then_MarksSignatureInvalid()
    {
        // Arrange
        DateTime now = new(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc);
        using RSA rsa = RSA.Create(2048);
        using X509Certificate2 cert = CreateCaCertificate(rsa, now.AddYears(-1), now.AddYears(2));
        byte[] basePdf = BuildClassicXrefPdf(new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Annots [ 4 0 R ] >>"),
            [4] = Encoding.ASCII.GetBytes("<< /Type /Annot /Subtype /Stamp /Rect [ 10 10 100 50 ] /AP << /N 5 0 R >> >>"),
            [5] = Encoding.ASCII.GetBytes("<< /Type /XObject /Subtype /Form /BBox [ 0 0 90 40 ] /Length 8 >>\nstream\n0 0 0 rg\nendstream")
        }, rootId: 1, out _);

        byte[] signedPdf = PdfSignatureVerifier.SignWithCertificate(basePdf, cert, new PdfCertificateSignOptions
        {
            SigningTimeUtc = now
        });
        byte[] tamperedPdf;
        using (PdfReaderDocument signedDoc = PdfReaderDocument.Open(signedPdf))
        {
            var updates = new SortedDictionary<int, byte[]>
            {
                [5] = Encoding.ASCII.GetBytes("<< /Type /XObject /Subtype /Form /BBox [ 0 0 90 40 ] /Length 8 >>\nstream\n1 0 0 rg\nendstream")
            };
            tamperedPdf = PdfOverlaySupport.AppendIncrementalSection(signedDoc, updates, signedDoc.MaxObjectId + 1);
        }
        var verifyOpts = new PdfSignatureVerificationOptions
        {
            TrustedRootCertificates = [cert],
            VerificationTimeUtc = now
        };

        // Act
        PdfDocumentSignatureVerificationReport report = PdfSignatureVerifier.Verify(tamperedPdf, verifyOpts);

        // Assert
        Assert.AreEqual(1, report.TotalSignatures);
        Assert.IsFalse(report.Signatures[0].IsValid);
    }

    /// <summary>
    /// 驗證 AES 加密 PDF 中包含未加密 <c>/Type /Sig</c> 之 <c>/Contents</c> 十六進位字串（非 16 位元組倍數）時，
    /// 以密碼開啟不會觸發解密例外且能保留原始未加密之 <c>/Contents</c> 位元組（#224 #8）。
    /// </summary>
    [TestMethod]
    public void Given_EncryptedPdfWithUnencryptedSigContents_When_OpeningWithPassword_Then_PreservesRawSigContents()
    {
        // Arrange
        byte[] rawSigContents = [0x30, 0x82, 0x00, 0x05, 0xDE, 0xAD, 0xBE]; // 7 bytes (non-AES block size)
        byte[] pdf = BuildEncryptedPdfWithCustomObjects(
            password: "secret",
            stmF: "StdCF",
            buildExtraObjects: (enc, objects) =>
            {
                string hex = Convert.ToHexString(rawSigContents);
                objects[4] = Encoding.ASCII.GetBytes(
                    $"<< /Type /Sig /Filter /Adobe.PPKLite /ByteRange [ 0 1 2 3 ] /Contents <{hex}> >>");
            },
            catalogExtra: "/AcroForm << /Fields [ 5 0 R ] >>",
            extraRawObjects: new Dictionary<int, byte[]>
            {
                [5] = Encoding.ASCII.GetBytes("<< /FT /Sig /T (Sig1) /V 4 0 R >>")
            });

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf, new PdfReadOptions { Password = "secret" });
        PdfDict? sigDict = doc.ResolveObject(4) as PdfDict;
        PdfString? contents = sigDict is not null && sigDict.TryGet("Contents", out PdfObject? rawContents) ? rawContents as PdfString : null;

        // Assert
        Assert.IsNotNull(contents);
        CollectionAssert.AreEqual(rawSigContents, contents.RawBytes);
    }

    /// <summary>
    /// 驗證當加密 PDF 宣告 <c>/StmF /Identity</c> 但單一串流明確指定 <c>/Filter [/Crypt /FlateDecode]</c> 與 <c>/Name /StdCF</c> 時，
    /// 串流讀取必須以明確覆寫之加密演算法解密並正確還原明文（#224 #9）。
    /// </summary>
    [TestMethod]
    public void Given_EncryptedPdfWithIdentityStmFAndExplicitCryptFilter_When_GetStreamBytes_Then_DecryptsPayload()
    {
        // Arrange
        byte[] expectedPlain = Encoding.ASCII.GetBytes("EXPLICIT_CRYPT_FILTER_OK");
        byte[] compressed = PdfWriterEngine.CompressZlib(expectedPlain);
        byte[] pdf = BuildEncryptedPdfWithCustomObjects(
            password: "secret",
            stmF: "Identity",
            buildExtraObjects: (enc, objects) =>
            {
                byte[] plainStreamObj = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture,
                        $"<< /Filter [ /Crypt /FlateDecode ] /DecodeParms [ << /Type /CryptFilterDecodeParms /Name /StdCF >> null ] /Length {compressed.Length} >>"),
                    compressed);
                objects[4] = enc.EncryptUncompressedObjectBytes(4, plainStreamObj);
            });

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf, new PdfReadOptions { Password = "secret" });
        PdfStream? stm = doc.ResolveObject(4) as PdfStream;
        byte[] actualPlain = stm is not null ? doc.GetStreamBytes(stm) : [];

        // Assert
        CollectionAssert.AreEqual(expectedPlain, actualPlain);
    }

    /// <summary>
    /// 驗證加密 PDF 內含 <c>/Catalog /DSS</c>（<c>/Certs</c>、<c>/OCSPs</c>、<c>/CRLs</c>）時，
    /// 以正確密碼呼叫 <see cref="PdfLtvSignatureWriter.InspectLtv"/> 不得提早略過，必須回報正確數量與位元組位移（#224 #10）。
    /// </summary>
    [TestMethod]
    public void Given_EncryptedPdfWithDssDictionary_When_InspectLtvWithPassword_Then_ReportsDssAndCounts()
    {
        // Arrange
        byte[] dummyDer = [0x30, 0x03, 0x02, 0x01, 0x01];
        byte[] pdf = BuildEncryptedPdfWithCustomObjects(
            password: "secret",
            stmF: "StdCF",
            buildExtraObjects: (enc, objects) =>
            {
                byte[] derStream = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Length {dummyDer.Length} >>"),
                    dummyDer);
                objects[4] = Encoding.ASCII.GetBytes("<< /Type /DSS /Certs [ 5 0 R ] /OCSPs [ 6 0 R ] /CRLs [ 7 0 R ] >>");
                objects[5] = enc.EncryptUncompressedObjectBytes(5, derStream);
                objects[6] = enc.EncryptUncompressedObjectBytes(6, derStream);
                objects[7] = enc.EncryptUncompressedObjectBytes(7, derStream);
            },
            catalogExtra: "/DSS 4 0 R");
        var readOpts = new PdfReadOptions { Password = "secret" };

        // Act
        PdfLtvInspectionInfo info = PdfLtvSignatureWriter.InspectLtv(pdf, readOpts);
        long? maxOffset = PdfLtvSignatureWriter.GetDssMaxObjectByteOffset(pdf, readOpts);

        // Assert
        Assert.IsTrue(info.HasDss);
        Assert.AreEqual(1, info.CertificateCount);
        Assert.AreEqual(1, info.OcspCount);
        Assert.AreEqual(1, info.CrlCount);
        Assert.IsTrue(maxOffset is > 0);
    }

    /// <summary>
    /// 驗證當 <c>BDC</c> 內巢狀包含 <c>BMC ... EMC</c> 且具備 <c>/ActualText</c>、<c>/Alt</c>、<c>/E</c> 與 <c>/StructTreeRoot</c> 時，
    /// 去識別化必須正確追蹤標記深度並同步清除內容串流與結構樹中的機密文字（#224 #11）。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithNestedBmcInsideBdcActualTextAltE_When_Redacting_Then_ScrubsStreamAndStructTree()
    {
        // Arrange
        const string content = "BT /F1 12 Tf 72 700 Td " +
                               "/Span << /MCID 0 /ActualText (SECRET_ACTUAL) /Alt (SECRET_ALT) /E (SECRET_EXP) >> BDC " +
                               "/Artifact BMC (x) Tj EMC (SECRET_BODY) Tj EMC ET";
        byte[] contentBytes = Encoding.ASCII.GetBytes(content);
        byte[] pdf = BuildClassicXrefPdf(new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R /StructTreeRoot 6 0 R >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>"),
            [4] = Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
            [5] = PdfWriterEngine.BuildStreamObject(string.Create(CultureInfo.InvariantCulture, $"<< /Length {contentBytes.Length} >>"), contentBytes),
            [6] = Encoding.ASCII.GetBytes("<< /Type /StructTreeRoot /K [ 7 0 R ] >>"),
            [7] = Encoding.ASCII.GetBytes("<< /Type /StructElem /S /Span /Pg 3 0 R /K 0 /ActualText (SECRET_ACTUAL) /Alt (SECRET_ALT) /E (SECRET_EXP) >>")
        }, rootId: 1, out _);
        var box = new PdfRedactionBox(PageNumber: 1, NormalizedLeft: 0.0, NormalizedTop: 0.0, NormalizedWidth: 1.0, NormalizedHeight: 1.0);

        // Act
        byte[] redacted = PdfTextRedactor.Apply(pdf, [box]);
        using PdfReaderDocument reopened = PdfReaderDocument.Open(redacted);
        string rawStream = ReadPageContentStreamText(reopened, reopened.GetPage(1));
        PdfDict? structElem = reopened.ResolveObject(7) as PdfDict;

        // Assert
        Assert.IsFalse(rawStream.Contains("SECRET_ACTUAL", StringComparison.Ordinal));
        Assert.IsFalse(rawStream.Contains("SECRET_ALT", StringComparison.Ordinal));
        Assert.IsFalse(rawStream.Contains("SECRET_EXP", StringComparison.Ordinal));
        Assert.IsFalse(structElem?.ContainsKey("ActualText") ?? false);
        Assert.IsFalse(structElem?.ContainsKey("Alt") ?? false);
        Assert.IsFalse(structElem?.ContainsKey("E") ?? false);
    }

    /// <summary>
    /// 驗證去識別化針對 XML 跳脫之 XMP 機密字詞（<c>R&amp;amp;D</c>）、頁面縮圖 <c>/Thumb</c> 與多層 <c>/Parent</c> 表單欄位之
    /// <c>/V</c>/<c>/TU</c> 能徹底清除不殘留（#224 #12）。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithXmlEscapedXmpThumbAndMultiLevelParentWidget_When_Redacting_Then_ScrubsAllLeaks()
    {
        // Arrange
        const string content = "BT /F1 12 Tf 72 700 Td (R&D) Tj ET";
        byte[] contentBytes = Encoding.ASCII.GetBytes(content);
        const string xmpXml = "<?xpacket begin='' id='W5M0MpCehiHzreSzNTczkc9d'?>" +
                              "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>" +
                              "<rdf:Description xmlns:dc='http://purl.org/dc/elements/1.1/'><dc:title>Project R&amp;D Plan</dc:title></rdf:Description>" +
                              "</rdf:RDF></x:xmpmeta><?xpacket end='w'?>";
        byte[] xmpBytes = Encoding.UTF8.GetBytes(xmpXml);
        byte[] thumbBytes = [0xFF, 0x00, 0xAA, 0x55];
        byte[] pdf = BuildClassicXrefPdf(new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R /Metadata 6 0 R /AcroForm << /Fields [ 9 0 R ] >> >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R /Thumb 7 0 R /Annots [ 8 0 R ] >>"),
            [4] = Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
            [5] = PdfWriterEngine.BuildStreamObject(string.Create(CultureInfo.InvariantCulture, $"<< /Length {contentBytes.Length} >>"), contentBytes),
            [6] = PdfWriterEngine.BuildStreamObject(string.Create(CultureInfo.InvariantCulture, $"<< /Type /Metadata /Subtype /XML /Length {xmpBytes.Length} >>"), xmpBytes),
            [7] = PdfWriterEngine.BuildStreamObject(string.Create(CultureInfo.InvariantCulture, $"<< /Width 1 /Height 1 /Length {thumbBytes.Length} >>"), thumbBytes),
            [8] = Encoding.ASCII.GetBytes("<< /Type /Annot /Subtype /Widget /Rect [ 50 680 200 720 ] /Parent 10 0 R >>"),
            [9] = Encoding.ASCII.GetBytes("<< /T (RootGroup) /V (R&D) /TU (R&D) /Kids [ 10 0 R ] >>"),
            [10] = Encoding.ASCII.GetBytes("<< /T (MidGroup) /Parent 9 0 R /V (R&D) /Kids [ 8 0 R ] >>")
        }, rootId: 1, out _);
        var box = new PdfRedactionBox(PageNumber: 1, NormalizedLeft: 0.0, NormalizedTop: 0.0, NormalizedWidth: 1.0, NormalizedHeight: 1.0);

        // Act
        byte[] redacted = PdfTextRedactor.Apply(pdf, [box]);
        using PdfReaderDocument reopened = PdfReaderDocument.Open(redacted);
        bool hasThumb = reopened.GetPage(1).PageDict.ContainsKey("Thumb");
        string scrubbedXmp = reopened.Catalog is not null &&
                             reopened.Catalog.TryGet("Metadata", out PdfObject? m) &&
                             reopened.ResolveStream(m) is { } ms
            ? Encoding.UTF8.GetString(reopened.GetStreamBytes(ms))
            : string.Empty;
        PdfDict? rootField = reopened.ResolveObject(9) as PdfDict;

        // Assert
        Assert.IsFalse(hasThumb);
        Assert.IsFalse(scrubbedXmp.Contains("R&amp;D", StringComparison.Ordinal));
        Assert.IsFalse(scrubbedXmp.Contains("R&D", StringComparison.Ordinal));
        Assert.IsFalse(rootField?.ContainsKey("V") ?? false);
        Assert.IsFalse(rootField?.ContainsKey("TU") ?? false);
    }

    private static X509Certificate2 CreateCaCertificate(RSA rsa, DateTime notBeforeUtc, DateTime notAfterUtc)
    {
        var req = new CertificateRequest("CN=MorionTestRootCA", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        return req.CreateSelfSigned(new DateTimeOffset(notBeforeUtc), new DateTimeOffset(notAfterUtc));
    }

    private static X509Certificate2 CreateLeafCertificate(RSA leafRsa, X509Certificate2 issuer, DateTime notBeforeUtc, DateTime notAfterUtc)
    {
        var req = new CertificateRequest("CN=MorionTestSigner", leafRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        byte[] serial = [0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF];
        using X509Certificate2 pubLeaf = req.Create(issuer, new DateTimeOffset(notBeforeUtc), new DateTimeOffset(notAfterUtc), serial);
        return pubLeaf.CopyWithPrivateKey(leafRsa);
    }

    private static byte[] BuildSignedCrl(
        X509Certificate2 issuer,
        DateTime thisUpdate,
        DateTime nextUpdate,
        byte[]? revokedSerial,
        DateTime? revocationTime)
    {
        var crlBuilder = new CertificateRevocationListBuilder();
        if (revokedSerial is not null && revocationTime.HasValue)
        {
            byte[] serialBigEndian = (byte[])revokedSerial.Clone();
            Array.Reverse(serialBigEndian);
            crlBuilder.AddEntry(serialBigEndian, new DateTimeOffset(revocationTime.Value), X509RevocationReason.KeyCompromise);
        }
        return crlBuilder.Build(
            issuer,
            crlNumber: BigInteger.One,
            nextUpdate: new DateTimeOffset(nextUpdate),
            hashAlgorithm: HashAlgorithmName.SHA256,
            rsaSignaturePadding: RSASignaturePadding.Pkcs1,
            thisUpdate: new DateTimeOffset(thisUpdate));
    }

    private static byte[] BuildEmbeddedEContentCmsWithoutSignedAttrs(byte[] embeddedContent, RSA rsa, X509Certificate2 cert)
    {
        byte[] signature = rsa.SignData(embeddedContent, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        byte[] serialBigEndian = cert.GetSerialNumber();
        Array.Reverse(serialBigEndian);

        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidIdSignedData);
            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
            {
                using (writer.PushSequence())
                {
                    writer.WriteInteger(1);
                    using (writer.PushSetOf())
                    {
                        using (writer.PushSequence())
                        {
                            writer.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidSha256);
                            writer.WriteNull();
                        }
                    }
                    using (writer.PushSequence())
                    {
                        writer.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidIdData);
                        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
                        {
                            writer.WriteOctetString(embeddedContent);
                        }
                    }
                    using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
                    {
                        writer.WriteEncodedValue(cert.RawData);
                    }
                    using (writer.PushSetOf())
                    {
                        using (writer.PushSequence())
                        {
                            writer.WriteInteger(1);
                            using (writer.PushSequence())
                            {
                                writer.WriteEncodedValue(cert.IssuerName.RawData);
                                writer.WriteInteger(new BigInteger(serialBigEndian, isUnsigned: true, isBigEndian: true));
                            }
                            using (writer.PushSequence())
                            {
                                writer.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidSha256);
                                writer.WriteNull();
                            }
                            using (writer.PushSequence())
                            {
                                writer.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidSha256WithRsa);
                                writer.WriteNull();
                            }
                            writer.WriteOctetString(signature);
                        }
                    }
                }
            }
        }
        return writer.Encode();
    }

    private static byte[] BuildEncryptedPdfWithCustomObjects(
        string password,
        string stmF,
        Action<PdfWriteEncryptor, SortedDictionary<int, byte[]>> buildExtraObjects,
        string catalogExtra = "",
        Dictionary<int, byte[]>? extraRawObjects = null)
    {
        byte[] fileId = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        var encOpts = new PdfEncryptionOptions
        {
            Algorithm = PdfEncryptionAlgorithm.Aes256,
            UserPassword = password,
            OwnerPassword = password
        };
        PdfWriteEncryptor enc = PdfWriteEncryptor.Create(encOpts, fileId);
        string encDictText = Encoding.ASCII.GetString(enc.BuildEncryptDictionaryBytes());
        if (!string.Equals(stmF, "StdCF", StringComparison.Ordinal))
            encDictText = encDictText.Replace("/StmF /StdCF", "/StmF /" + stmF, StringComparison.Ordinal);

        var objects = new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes($"<< /Type /Catalog /Pages 2 0 R {catalogExtra} >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] >>"),
            [90] = Encoding.ASCII.GetBytes(encDictText)
        };
        buildExtraObjects(enc, objects);
        if (extraRawObjects is not null)
        {
            foreach (KeyValuePair<int, byte[]> kvp in extraRawObjects)
                objects[kvp.Key] = enc.EncryptUncompressedObjectBytes(kvp.Key, kvp.Value);
        }

        string idHex = Convert.ToHexString(fileId);
        return BuildClassicXrefPdf(
            objects,
            rootId: 1,
            out _,
            trailerExtra: string.Create(CultureInfo.InvariantCulture, $"/Encrypt 90 0 R /ID [ <{idHex}> <{idHex}> ]"));
    }

    private static byte[] BuildMinimalXfaPdf(string xfaXml)
    {
        byte[] xmlBytes = Encoding.UTF8.GetBytes(xfaXml);
        return BuildClassicXrefPdf(new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [] /XFA 4 0 R >> >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] >>"),
            [4] = PdfWriterEngine.BuildStreamObject(string.Create(CultureInfo.InvariantCulture, $"<< /Length {xmlBytes.Length} >>"), xmlBytes)
        }, rootId: 1, out _);
    }

    private static byte[] BuildPdfWithCraftedObjStm()
    {
        using var ms = new MemoryStream();
        WriteAscii(ms, "%PDF-1.7\n");
        long obj11Pos = ms.Position;
        WriteAscii(ms, "11 0 obj\n<< /Type /ObjStm /N 1000000000 /First 0 /Length 0 >>\nstream\n\nendstream\nendobj\n");
        long xrefPos = ms.Position;
        // Index [10 2]: obj 10 -> type 2 in ObjStm 11 index 0; obj 11 -> type 1 at obj11Pos
        byte[] rawEntries = new byte[14];
        rawEntries[0] = 2;
        BinaryPrimitives.WriteUInt32BigEndian(rawEntries.AsSpan(1, 4), 11);
        rawEntries[7] = 1;
        BinaryPrimitives.WriteUInt32BigEndian(rawEntries.AsSpan(8, 4), (uint)obj11Pos);
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture,
            $"12 0 obj\n<< /Type /XRef /Size 13 /W [ 1 4 2 ] /Index [ 10 2 ] /Root 1 0 R /Length {rawEntries.Length} >>\nstream\n"));
        ms.Write(rawEntries);
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"\nendstream\nendobj\nstartxref\n{xrefPos}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static byte[] BuildClassicXrefPdf(
        SortedDictionary<int, byte[]> objects,
        int rootId,
        out Dictionary<int, long> offsets,
        string trailerExtra = "")
    {
        offsets = [];
        using var ms = new MemoryStream();
        WriteAscii(ms, "%PDF-1.7\n");
        int maxId = 0;
        foreach (KeyValuePair<int, byte[]> kvp in objects)
        {
            offsets[kvp.Key] = ms.Position;
            if (kvp.Key > maxId) maxId = kvp.Key;
            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{kvp.Key} 0 obj\n"));
            ms.Write(kvp.Value);
            WriteAscii(ms, "\nendobj\n");
        }

        long xrefPos = ms.Position;
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"xref\n0 {maxId + 1}\n0000000000 65535 f \n"));
        for (int id = 1; id <= maxId; id++)
        {
            if (offsets.TryGetValue(id, out long off))
                WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{off:D10} 00000 n \n"));
            else
                WriteAscii(ms, "0000000000 65535 f \n");
        }
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {maxId + 1} /Root {rootId} 0 R {trailerExtra} >>\nstartxref\n{xrefPos}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static string ReadPageContentStreamText(PdfReaderDocument doc, PdfReaderPage page)
    {
        if (!page.PageDict.TryGet("Contents", out PdfObject? rawContents))
            return string.Empty;
        var sb = new StringBuilder();
        if (doc.ResolveStream(rawContents) is { } singleStm)
        {
            sb.Append(Encoding.Latin1.GetString(doc.GetStreamBytes(singleStm)));
        }
        else if (doc.ResolveArray(rawContents) is { } arr)
        {
            foreach (PdfObject item in arr.Items)
            {
                if (doc.ResolveStream(item) is { } stm)
                    sb.Append(Encoding.Latin1.GetString(doc.GetStreamBytes(stm))).Append('\n');
            }
        }
        return sb.ToString();
    }

    private static void WriteAscii(Stream s, string text) => s.Write(Encoding.ASCII.GetBytes(text));
}
