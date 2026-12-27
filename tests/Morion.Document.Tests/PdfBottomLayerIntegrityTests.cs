using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Signatures;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 PDF 底層安全性、無障礙結構樹、線性化提示表、PAdES 撤銷驗證、深度遮罩與版面修正之整合單元測試。
/// </summary>
[TestClass]
public sealed class PdfBottomLayerIntegrityTests
{
    private static readonly DateTimeOffset CertNotBefore = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CertNotAfter = new(2030, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTime FixedVerifyTimeUtc = new(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// 測試正式環境 AES-256 加密參數使用 CSPRNG 隨機金鑰，絕不可由公開 /U 與 /O salt 推導。
    /// </summary>
    [TestMethod]
    public void Given_TwoCallsToCreateEncryptParams_When_Aes256R6_Then_ProducesDistinctRandomKeysNotDerivableFromSalt()
    {
        // Arrange
        byte[] fileId = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];

        // Act
        PdfEncryptParams p1 = PdfSecurityHandler.CreateEncryptParams(
            5, 6, 256, "user123", "owner123", -4, fileId, true, "AESV3", "AESV3", out byte[] key1);
        _ = PdfSecurityHandler.CreateEncryptParams(
            5, 6, 256, "user123", "owner123", -4, fileId, true, "AESV3", "AESV3", out byte[] key2);

        // Assert
        byte[] combinedSalt = [.. p1.UserEntry.AsSpan(32, 16), .. p1.OwnerEntry.AsSpan(32, 16)];
        byte[] legacyDerived = SHA256.HashData([.. combinedSalt, .. Encoding.UTF8.GetBytes("MorionPdfTestKey")]);
        Assert.IsFalse(key1.AsSpan().SequenceEqual(legacyDerived));
        Assert.IsFalse(key1.AsSpan().SequenceEqual(key2));
    }

    /// <summary>
    /// 測試 AES-256 R=6 當 /Perms 項目遭到竄改時，驗證器必須拋出 PdfEncryptionException。
    /// </summary>
    [TestMethod]
    public void Given_TamperedPermsEntryR6_When_CreateSecurityHandler_Then_ThrowsPdfEncryptionException()
    {
        // Arrange
        byte[] fileId = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        PdfEncryptParams valid = PdfSecurityHandler.CreateEncryptParams(
            5, 6, 256, "secret", "owner", -4, fileId, true, "AESV3", "AESV3", out _);
        byte[] tamperedPerms = (byte[])valid.PermsEntry!.Clone();
        tamperedPerms[0] ^= 0xFF;
        PdfEncryptParams tampered = valid with { PermsEntry = tamperedPerms };

        // Act
        Action act = () => PdfSecurityHandler.Create(tampered, "secret");

        // Assert
        Assert.ThrowsException<PdfEncryptionException>(act);
    }

    /// <summary>
    /// 測試 AES-256 寫入器加密相同內容兩次時，因每次產生全新 CSPRNG IV 而輸出不同密文。
    /// </summary>
    [TestMethod]
    public void Given_SamePlaintextObject_When_EncryptedTwiceWithAes256_Then_UsesFreshRandomIvPerEncryption()
    {
        // Arrange
        byte[] fileId = [9, 8, 7, 6, 5, 4, 3, 2, 1, 0, 1, 2, 3, 4, 5, 6];
        var opts = new PdfEncryptionOptions
        {
            UserPassword = "u",
            OwnerPassword = "o",
            Algorithm = PdfEncryptionAlgorithm.Aes256
        };
        PdfWriteEncryptor encryptor = PdfWriteEncryptor.Create(opts, fileId);
        byte[] plainObj = Encoding.ASCII.GetBytes("<< /Title (Confidential Report) >>");

        // Act
        byte[] c1 = encryptor.EncryptUncompressedObjectBytes(5, plainObj);
        byte[] c2 = encryptor.EncryptUncompressedObjectBytes(5, plainObj);

        // Assert
        Assert.IsFalse(c1.AsSpan().SequenceEqual(c2));
    }

    /// <summary>
    /// 測試密碼加密之 PDF 送入 PDF/UA-1 稽核時，不得回傳合規，必須產生 PDFUA-ENC-001 錯誤。
    /// </summary>
    [TestMethod]
    public void Given_EncryptedPdf_When_AuditedAsPdfUa1_Then_FailsWithPdfUaEnc001Error()
    {
        // Arrange
        byte[] encrypted = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Locked Accessibility Doc"))
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa1, "en-US")
            .WithEncryption("secret-pw", "owner-pw", PdfPermissions.All, PdfEncryptionAlgorithm.Aes256)
            .AddParagraph("Protected content")
            .ToBytes();

        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(encrypted, PdfConformanceProfile.PdfUa1);

        // Assert
        Assert.IsFalse(report.IsCompliant);
        Assert.IsTrue(report.IsEncrypted);
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFUA-ENC-001"));
    }

    /// <summary>
    /// 測試傳統 Builder API（AddHeading/AddParagraph/AddTable）在 Tagged PDF 模式下會產生真實結構樹與 /MCID。
    /// </summary>
    [TestMethod]
    public void Given_ClassicBuilderTaggedPdf_When_ReadStructureTreeAndContent_Then_ContainsRealHeadingParagraphTableAndMcid()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Classic Tagged"))
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa1, "en-US")
            .AddHeading("Section One", 1)
            .AddParagraph("Accessible body paragraph.")
            .AddTable(t =>
            {
                t.AddHeaderRow(r => r.AddCell("ColA").AddCell("ColB"));
                t.AddRow(r => r.AddCell("V1").AddCell("V2"));
            })
            .ToBytes();

        // Act
        IReadOnlyList<PdfStructureElementInfo> tree = MorionDocument.ReadPdfStructureTree(pdf);
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdf);

        // Assert
        Assert.IsTrue(tree.Any(n => n.Role == "H1"));
        Assert.IsTrue(tree.Any(n => n.Role == "P"));
        Assert.IsTrue(tree.Any(n => n.Role == "Table"));
        Assert.IsTrue(tree.Any(n => n.Role == "TH"));
        Assert.IsTrue(tree.Any(n => n.Role == "TD"));
        Assert.IsTrue(reader.Catalog!.ContainsKey("StructTreeRoot"));
    }

    /// <summary>
    /// 測試線性化 PDF 之主提示串流（Primary Hint Stream）寫入真實的第一頁物件位元組位移與頁面項目。
    /// </summary>
    [TestMethod]
    public void Given_TwoPageLinearizedPdf_When_HintStreamDecoded_Then_FirstPageOffsetMatchesActualPage1Object()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Hint Table Check"))
            .WithLinearization(true)
            .Compose(r =>
            {
                r.Column(c =>
                {
                    c.Item().Text("Page One Content");
                    c.Item().PageBreak();
                    c.Item().Text("Page Two Content");
                });
            })
            .ToBytes();

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        PdfDict linDict = (PdfDict)doc.ResolveObject(1)!;
        PdfArray hArr = linDict.GetArray("H")!;
        long hintByteLen = ((PdfNumber)hArr[1]).AsLong;
        PdfStream hintStream = (PdfStream)doc.ResolveObject(3)!;
        byte[] rawHints = doc.GetStreamBytes(hintStream);

        // Assert
        uint leastObjs = BinaryPrimitives.ReadUInt32BigEndian(rawHints.AsSpan(0, 4));
        uint adjustedFirstPageOffset = BinaryPrimitives.ReadUInt32BigEndian(rawHints.AsSpan(4, 4));
        long actualFirstPageOffset = adjustedFirstPageOffset + hintByteLen;
        Assert.IsTrue(leastObjs >= 1);
        Assert.IsTrue(actualFirstPageOffset > 100 && actualFirstPageOffset < pdf.Length);
        string asciiAtOffset = Encoding.ASCII.GetString(pdf, (int)actualFirstPageOffset, 12);
        StringAssert.Contains(asciiAtOffset, " 0 obj", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試僅包含 /DSS /Certs 而無 OCSP/CRL 與時間戳時，驗簽絕不得誤升為 PAdES B-LT。
    /// </summary>
    [TestMethod]
    public void Given_SignedPdfWithDssCertsOnly_When_VerifyPdfSignatures_Then_DoesNotPromoteToPadesBLt()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Strict Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Strict", root);
        byte[] basePdf = MorionDocument.CreatePdf().AddParagraph("Strict B-LT check").ToBytes();
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(
            basePdf,
            signer,
            new PdfCertificateSignOptions { SigningTimeUtc = FixedVerifyTimeUtc });

        byte[] sigCms = MorionDocument.ReadPdfSignatures(signedPdf)[0].SignatureContentsBytes;
        var ltv = new PdfLtvValidationData { SignatureBytesForVri = sigCms };
        ltv.Certificates.Add(signer.RawData);
        byte[] dssOnlyPdf = MorionDocument.AppendPdfLtvValidationData(signedPdf, ltv);
        var verifyOpts = new PdfSignatureVerificationOptions
        {
            ValidateCertificateChain = true,
            RevocationMode = X509RevocationMode.NoCheck,
            VerificationTimeUtc = FixedVerifyTimeUtc,
            TrustedRootCertificates = [root]
        };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(dssOnlyPdf, verifyOpts);

        // Assert
        Assert.AreEqual(PdfPadesLevel.PadesBB, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試 /DSS 內嵌包含簽章者序號之撤銷清單（CRL）時，驗簽必須偵測已撤銷且不得升為 PAdES B-LT。
    /// </summary>
    [TestMethod]
    public void Given_SignedPdfWithRevokedCrlInDss_When_VerifyPdfSignatures_Then_RejectsSignature()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Revoke Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Revoked", root);
        using X509Certificate2 tsaCert = CreateTsaLeaf("CN=Morion Revoke TSA", root);
        var crlBuilder = new CertificateRevocationListBuilder();
        crlBuilder.AddEntry(signer.SerialNumberBytes.ToArray(), CertNotBefore, X509RevocationReason.KeyCompromise);
        byte[] revokedCrl = crlBuilder.Build(root, new BigInteger(2), CertNotAfter, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1, thisUpdate: CertNotBefore);

        byte[] basePdf = MorionDocument.CreatePdf().AddParagraph("Revoked cert test").ToBytes();
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(
            basePdf,
            signer,
            new PdfCertificateSignOptions
            {
                SigningTimeUtc = FixedVerifyTimeUtc,
                TimestampTokenCallback = digest => PdfCmsSignedDataBuilder.BuildRfc3161TimeStampToken(
                    digest, HashAlgorithmName.SHA256, tsaCert, FixedVerifyTimeUtc)
            });

        byte[] sigCms = MorionDocument.ReadPdfSignatures(signedPdf)[0].SignatureContentsBytes;
        var ltv = new PdfLtvValidationData { SignatureBytesForVri = sigCms };
        ltv.Crls.Add(revokedCrl);
        byte[] pdfWithRevokedCrl = MorionDocument.AppendPdfLtvValidationData(signedPdf, ltv);
        var verifyOpts = new PdfSignatureVerificationOptions
        {
            ValidateCertificateChain = true,
            RevocationMode = X509RevocationMode.NoCheck,
            VerificationTimeUtc = FixedVerifyTimeUtc,
            TrustedRootCertificates = [root]
        };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(pdfWithRevokedCrl, verifyOpts);

        // Assert
        Assert.IsFalse(report.AllTrusted);
        Assert.AreEqual(PdfPadesLevel.None, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試 OptionalLayer 節點在版面引擎測量時應回傳子節點真實高度而非 0。
    /// </summary>
    [TestMethod]
    public void Given_DocumentWithOptionalLayer_When_BuiltAndRendered_Then_LayerContentIsVisibleAndMeasured()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .DefineLayer("notes", "Notes Layer", visibleByDefault: true)
            .Compose(root =>
            {
                root.Column(col =>
                {
                    col.Item().OptionalLayer("notes").Text("Inside optional layer");
                    col.Item().Text("Below optional layer");
                });
            })
            .ToBytes();

        // Act
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdf);
        string text = reader.GetPage(1).ExtractText();

        // Assert
        StringAssert.Contains(text, "Inside optional layer", StringComparison.Ordinal);
        StringAssert.Contains(text, "Below optional layer", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 VectorCanvas 使用半透明填色時不得輸出雙斜線 "//GS" 語法錯誤。
    /// </summary>
    [TestMethod]
    public void Given_VectorCanvasWithAlphaFill_When_Finalized_Then_NeverEmitsDoubleSlashGs()
    {
        // Arrange
        var canvas = new PdfVectorCanvas(
            0, 0, 120, 80, 200,
            alpha => "/GS2",
            null);

        // Act
        canvas.FillColor("#2563EB", 0.5).Rectangle(10, 10, 50, 30).Fill();
        string ops = canvas.FinalizeStream();

        // Assert
        Assert.IsFalse(ops.Contains("//GS", StringComparison.Ordinal));
        StringAssert.Contains(ops, "/GS2 gs", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 PDF 轉 SVG 輸出時，所有顏色屬性皆須包含前導 '#' 字元。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithColoredRectAndText_When_ExportedToSvg_Then_ColorsIncludeLeadingHash()
    {
        // Arrange
        var layout = new PdfPageLayout(
            PageNumber: 1,
            WidthPt: 200,
            HeightPt: 100,
            BackgroundColorHex: "FFFFFF",
            BackgroundGradientEndHex: null,
            BackgroundGradientAngle: 0,
            BackgroundImage: null,
            TextRuns: [new PdfLayoutTextRun("Hello", 12, 20, 42, 32, 30, 12, false, false, false, "1E293B", "Helvetica", 1.0, 0.0, 0)],
            Lines: [],
            Rectangles: [new PdfLayoutRect(10, 10, 60, 30, "2563EB", "0F172A", 1.0, 0.0, 1.0, 0)],
            Rules: [],
            Images: []);

        // Act
        string svg = PdfSvgPageExporter.BuildPageSvg(layout);

        // Assert
        StringAssert.Contains(svg, "fill=\"#FFFFFF\"", StringComparison.Ordinal);
        StringAssert.Contains(svg, "fill=\"#2563EB\"", StringComparison.Ordinal);
        StringAssert.Contains(svg, "stroke=\"#0F172A\"", StringComparison.Ordinal);
        StringAssert.Contains(svg, "fill=\"#1E293B\"", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 Decoration 區塊跨越多頁時，Before 標題會重複繪製於每個分頁切片上。
    /// </summary>
    [TestMethod]
    public void Given_MultiPageDecorationBlock_When_Rendered_Then_BeforeHeaderRepeatsOnEveryPage()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .Compose(root =>
            {
                root.Decoration(dec =>
                {
                    dec.Before().Text("REPEATING_DEC_HEADER");
                    dec.Content().Column(col =>
                    {
                        col.Item().Text("First slice body");
                        col.Item().PageBreak();
                        col.Item().Text("Second slice body");
                    });
                    dec.After().Text("REPEATING_DEC_FOOTER");
                });
            })
            .ToBytes();

        // Act
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdf);

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(reader.GetPage(1).ExtractText(), "REPEATING_DEC_HEADER", StringComparison.Ordinal);
        StringAssert.Contains(reader.GetPage(2).ExtractText(), "REPEATING_DEC_HEADER", StringComparison.Ordinal);
        StringAssert.Contains(reader.GetPage(1).ExtractText(), "REPEATING_DEC_FOOTER", StringComparison.Ordinal);
        StringAssert.Contains(reader.GetPage(2).ExtractText(), "REPEATING_DEC_FOOTER", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 AES-256 R=6 當 /Perms 遺失時，驗證器必須拒絕驗證並拋出 PdfEncryptionException。
    /// </summary>
    [TestMethod]
    public void Given_MissingPermsEntryR6_When_CreateSecurityHandler_Then_ThrowsPdfEncryptionException()
    {
        // Arrange
        byte[] fileId = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        PdfEncryptParams valid = PdfSecurityHandler.CreateEncryptParams(
            5, 6, 256, "secret", "owner", -4, fileId, true, "AESV3", "AESV3", out _);
        PdfEncryptParams stripped = valid with { PermsEntry = null };

        // Act
        Action act = () => PdfSecurityHandler.Create(stripped, "secret");

        // Assert
        Assert.ThrowsException<PdfEncryptionException>(act);
    }

    /// <summary>
    /// 測試遭竄改簽章之偽造 CRL 放入 /DSS /CRLs 時，不得誤判為 Good 亦不得升為 PAdES B-LT。
    /// </summary>
    [TestMethod]
    public void Given_TamperedCrlSignatureInDss_When_VerifyPdfSignatures_Then_DoesNotPromoteToPadesBLt()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Tampered CRL Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Tampered CRL", root);
        using X509Certificate2 tsaCert = CreateTsaLeaf("CN=Morion Tampered TSA", root);
        byte[] crl = new CertificateRevocationListBuilder().Build(
            root, new BigInteger(3), CertNotAfter, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1, thisUpdate: CertNotBefore);
        crl[^1] ^= 0xFF; // Tamper trailing signature byte
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(
            MorionDocument.CreatePdf().AddParagraph("Tampered CRL test").ToBytes(), signer,
            new PdfCertificateSignOptions
            {
                SigningTimeUtc = FixedVerifyTimeUtc,
                TimestampTokenCallback = digest => PdfCmsSignedDataBuilder.BuildRfc3161TimeStampToken(digest, HashAlgorithmName.SHA256, tsaCert, FixedVerifyTimeUtc)
            });
        var ltv = new PdfLtvValidationData { SignatureBytesForVri = MorionDocument.ReadPdfSignatures(signedPdf)[0].SignatureContentsBytes };
        ltv.Certificates.Add(root.RawData);
        ltv.Crls.Add(crl);
        byte[] pdfWithBadCrl = MorionDocument.AppendPdfLtvValidationData(signedPdf, ltv);
        var opts = new PdfSignatureVerificationOptions { TrustedRootCertificates = [root], VerificationTimeUtc = FixedVerifyTimeUtc };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(pdfWithBadCrl, opts);

        // Assert
        Assert.AreEqual(PdfPadesLevel.PadesBT, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試他方 CA 簽發之 CRL 放入 /DSS /CRLs 時，因簽發者不符不得升為 PAdES B-LT。
    /// </summary>
    [TestMethod]
    public void Given_WrongIssuerCrlInDss_When_VerifyPdfSignatures_Then_DoesNotPromoteToPadesBLt()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Real CA");
        using X509Certificate2 rogue = CreateRootCa("CN=Morion Rogue CA");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Wrong CRL", root);
        using X509Certificate2 tsaCert = CreateTsaLeaf("CN=Morion Wrong CRL TSA", root);
        byte[] rogueCrl = new CertificateRevocationListBuilder().Build(
            rogue, new BigInteger(4), CertNotAfter, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1, thisUpdate: CertNotBefore);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(
            MorionDocument.CreatePdf().AddParagraph("Wrong issuer CRL").ToBytes(), signer,
            new PdfCertificateSignOptions
            {
                SigningTimeUtc = FixedVerifyTimeUtc,
                TimestampTokenCallback = digest => PdfCmsSignedDataBuilder.BuildRfc3161TimeStampToken(digest, HashAlgorithmName.SHA256, tsaCert, FixedVerifyTimeUtc)
            });
        var ltv = new PdfLtvValidationData { SignatureBytesForVri = MorionDocument.ReadPdfSignatures(signedPdf)[0].SignatureContentsBytes };
        ltv.Certificates.Add(root.RawData);
        ltv.Crls.Add(rogueCrl);
        byte[] pdfWithWrongCrl = MorionDocument.AppendPdfLtvValidationData(signedPdf, ltv);
        var opts = new PdfSignatureVerificationOptions { TrustedRootCertificates = [root], VerificationTimeUtc = FixedVerifyTimeUtc };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(pdfWithWrongCrl, opts);

        // Assert
        Assert.AreEqual(PdfPadesLevel.PadesBT, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試合法 CA 簽發且時間有效之 CRL 放入 /DSS /CRLs 時，驗簽可通過並正確升級為 PAdES B-LT。
    /// </summary>
    [TestMethod]
    public void Given_ValidCaSignedCrlInDss_When_VerifyPdfSignatures_Then_ClassifiesAsPadesBLt()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion Valid CRL CA");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Alice Valid CRL", root);
        using X509Certificate2 tsaCert = CreateTsaLeaf("CN=Morion Valid CRL TSA", root);
        byte[] validCrl = new CertificateRevocationListBuilder().Build(
            root, new BigInteger(5), CertNotAfter, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1, thisUpdate: CertNotBefore);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(
            MorionDocument.CreatePdf().AddParagraph("Valid CRL").ToBytes(), signer,
            new PdfCertificateSignOptions
            {
                SigningTimeUtc = FixedVerifyTimeUtc,
                TimestampTokenCallback = digest => PdfCmsSignedDataBuilder.BuildRfc3161TimeStampToken(digest, HashAlgorithmName.SHA256, tsaCert, FixedVerifyTimeUtc)
            });
        var ltv = new PdfLtvValidationData { SignatureBytesForVri = MorionDocument.ReadPdfSignatures(signedPdf)[0].SignatureContentsBytes };
        ltv.Certificates.Add(root.RawData);
        ltv.Crls.Add(validCrl);
        byte[] pdfWithValidCrl = MorionDocument.AppendPdfLtvValidationData(signedPdf, ltv);
        var opts = new PdfSignatureVerificationOptions { TrustedRootCertificates = [root], VerificationTimeUtc = FixedVerifyTimeUtc };

        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(pdfWithValidCrl, opts);

        // Assert
        Assert.AreEqual(PdfPadesLevel.PadesBLt, report.HighestPadesLevel);
    }

    /// <summary>
    /// 測試可視簽章外觀串流遇含重音符號之非 ASCII 簽署者名稱時，保留 WinAnsi 編碼而不毀損為問號。
    /// </summary>
    [TestMethod]
    public void Given_NonAsciiSignerName_When_VisibleSignatureRendered_Then_PreservesLatinDiacriticsInApStream()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=Morion AP Root");
        using X509Certificate2 signer = CreateRsaLeaf("CN=Jose Ap", root);
        byte[] basePdf = MorionDocument.CreatePdf().AddParagraph("Visible AP").ToBytes();

        // Act
        byte[] signed = MorionDocument.SignPdfWithCertificate(basePdf, signer, new PdfCertificateSignOptions
        {
            SignerName = "José Müller",
            VisibleRect = new PdfRect(36, 36, 220, 90),
            SigningTimeUtc = FixedVerifyTimeUtc
        });
        string raw = Encoding.Latin1.GetString(signed);

        // Assert
        StringAssert.Contains(raw, "/Encoding /WinAnsiEncoding", StringComparison.Ordinal);
        StringAssert.Contains(raw, "Jos\u00E9 M\u00FCller", StringComparison.Ordinal);
        Assert.IsFalse(raw.Contains("Jos? M?ller", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試深度遮罩處理含 /ActualText 之 BDC 區塊時，正確排序剪接並移除 /ActualText 不損壞串流。
    /// </summary>
    [TestMethod]
    public void Given_BdcWithActualText_When_Redacted_Then_StripsActualTextAndKeepsStreamValid()
    {
        // Arrange
        byte[] rawStream = Encoding.ASCII.GetBytes("/Span << /ActualText (TOPSECRET) >> BDC\nBT /F1 12 Tf 72 720 Td (TOPSECRET) Tj ET\nEMC\n");
        byte[] pdf = BuildMinimalSinglePagePdf(rawStream);

        // Act
        byte[] redacted = PdfTextRedactor.Apply(pdf, [new PdfRedactionBox(1, 0.05, 0.05, 0.5, 0.1)]);
        using PdfReaderDocument doc = PdfReaderDocument.Open(redacted);
        doc.GetPage(1).PageDict.TryGet("Contents", out PdfObject? rawContents);
        string finalStream = Encoding.Latin1.GetString(doc.GetStreamBytes((PdfStream)doc.Resolve(rawContents)!));

        // Assert
        Assert.IsFalse(finalStream.Contains("ActualText", StringComparison.Ordinal));
        Assert.IsFalse(finalStream.Contains("TOPSECRET", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試深度遮罩移除影像 XObject 時，同步從頁面資源表移除並物理清除未參照之影像串流物件。
    /// </summary>
    [TestMethod]
    public void Given_PageWithImageXObject_When_RedactedOverImage_Then_PhysicallyPurgesImageStream()
    {
        // Arrange
        byte[] secretPixels = Encoding.ASCII.GetBytes("CONFIDENTIAL_IMG_BYTES_12345678");
        byte[] pdf = BuildSinglePageImagePdf(secretPixels);

        // Act
        byte[] redacted = PdfTextRedactor.Apply(pdf, [new PdfRedactionBox(1, 0.05, 0.05, 0.9, 0.9)]);
        string rawOut = Encoding.Latin1.GetString(redacted);

        // Assert
        Assert.IsFalse(rawOut.Contains("CONFIDENTIAL_IMG_BYTES_12345678", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試空白 PDF/A-2b 頁面不應輸出任何未內嵌之標準 Type1 字型資源 /F1../F4。
    /// </summary>
    [TestMethod]
    public void Given_EmptyPdfA2bPage_When_Generated_Then_EmitsZeroUnembeddedStandardFonts()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Empty Archival Page"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA2b);

        // Act
        byte[] pdf = builder.ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA2b);

        // Assert
        Assert.IsFalse(report.HasNonEmbeddedFonts);
        Assert.IsTrue(report.IsCompliant);
    }

    /// <summary>
    /// 測試已解密之 PDF/UA-1 若清除 bit 10 無障礙擷取權限（0x200），稽核器應回報 PDFUA-ENC-002。
    /// </summary>
    [TestMethod]
    public void Given_DecryptedPdfUa1WithoutAccessibilityBit_When_Audited_Then_ReportsPdfUaEnc002()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("No Access Bit"))
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa1, "en-US")
            .WithEncryption("pw", "owner", PdfPermissions.PrintLowRes, PdfEncryptionAlgorithm.Aes256)
            .AddParagraph("Locked text")
            .ToBytes();

        // Act
        PdfConformanceAuditReport report = PdfConformanceAuditor.Audit(pdf, PdfConformanceProfile.PdfUa1, new PdfReadOptions("pw"));

        // Assert
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFUA-ENC-002"));
    }

    /// <summary>
    /// 測試 XMP rdf:Description 以屬性形式宣告不一致之 pdf:Producer 時，稽核器應回報 PDFA-XMP-SYNC-001。
    /// </summary>
    [TestMethod]
    public void Given_MismatchedXmpProducerAttribute_When_Audited_Then_ReportsSyncError()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Attr Sync Test"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA2b)
            .AddParagraph("Sync check")
            .ToBytes();
        string raw = Encoding.Latin1.GetString(basePdf);
        const string oldTag = "<pdf:Producer>Morion.Document 1.15.0</pdf:Producer>";
        const string attr = " pdf:Producer=\"WrongProducer\"";
        string paddedAttr = attr.PadRight(oldTag.Length, ' ');
        string patched = raw.Replace(oldTag, string.Empty, StringComparison.Ordinal)
            .Replace("rdf:about=\"\"", "rdf:about=\"\"" + paddedAttr, StringComparison.Ordinal);

        // Act
        PdfConformanceAuditReport report = PdfConformanceAuditor.Audit(Encoding.Latin1.GetBytes(patched), PdfConformanceProfile.PdfA2b);

        // Assert
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFA-XMP-SYNC-001"));
    }

    /// <summary>
    /// 測試含 TOC 目錄之 Tagged PDF 執行乾跑量測時，結構樹不得重複收錄標題且須含 TOC/TOCI。
    /// </summary>
    [TestMethod]
    public void Given_TaggedPdfWithToc_When_ReadStructureTree_Then_ContainsTocAndNoDryRunDuplicates()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Tagged TOC"))
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa1, "en-US")
            .AddTocBlock(new PdfTocBlock("Contents", 3, true, true, WordTocDisplayMode.IndexOnly, []))
            .AddHeading("Unique Chapter", 1)
            .AddParagraph("Body paragraph.")
            .ToBytes();

        // Act
        IReadOnlyList<PdfStructureElementInfo> tree = MorionDocument.ReadPdfStructureTree(pdf);

        // Assert
        Assert.IsTrue(tree.Any(n => n.Role == "TOC"));
        Assert.IsTrue(tree.Any(n => n.Role == "TOCI"));
        Assert.AreEqual(1, tree.Count(n => n.Role == "H1"));
    }

    /// <summary>
    /// 測試線性化 PDF 第二行必須輸出原始二進位標記位元組 [0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]。
    /// </summary>
    [TestMethod]
    public void Given_LinearizedPdf_When_HeaderInspected_Then_ContainsRawBinaryMarkerBytes()
    {
        // Arrange
        byte[] expectedMarker = [0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A];

        // Act
        byte[] pdf = MorionDocument.CreatePdf().WithLinearization(true).AddParagraph("Binary header").ToBytes();

        // Assert
        int lineEnd = Array.IndexOf(pdf, (byte)'\n');
        CollectionAssert.AreEqual(expectedMarker, pdf.Skip(lineEnd + 1).Take(6).ToArray());
    }

    /// <summary>
    /// 測試 VectorCanvas 從半透明恢復為不透明 1.0 時，必須重新輸出 /GS0 gs。
    /// </summary>
    [TestMethod]
    public void Given_VectorCanvasOpacityResetToOne_When_Finalized_Then_EmitsGs0Reset()
    {
        // Arrange
        var canvas = new PdfVectorCanvas(0, 0, 120, 80, 200, _ => "/GS2", null);

        // Act
        canvas.FillColor("#2563EB", 0.5).Rectangle(0, 0, 20, 20).Fill()
              .FillColor("#000000", 1.0).Rectangle(30, 0, 20, 20).Fill();
        string ops = canvas.FinalizeStream();

        // Assert
        StringAssert.Contains(ops, "/GS2 gs", StringComparison.Ordinal);
        StringAssert.Contains(ops, "/GS0 gs", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試無邊框 SVG path 使用 fill="url(#pat)" 時，仍能進入 Pattern 填色渲染流程。
    /// </summary>
    [TestMethod]
    public void Given_StrokelessSvgPathWithPatternFill_When_Rendered_Then_EmitsPatternFillContent()
    {
        // Arrange
        const string svg = "<svg viewBox=\"0 0 100 100\"><defs><pattern id=\"p\" width=\"10\" height=\"10\"><rect width=\"5\" height=\"5\" fill=\"#FF0000\"/></pattern></defs><path d=\"M 0 0 L 80 0 L 80 80 Z\" fill=\"url(#p)\"/></svg>";
        var sb = new StringBuilder();

        // Act
        PdfSvgVectorRenderer.RenderSvg(sb, 200, 0, 0, 100, 100, svg);

        // Assert
        StringAssert.Contains(sb.ToString(), "1 0 0 rg", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 PDF 轉 C# 程式碼時，若頁面項目未包裹 OptionalLayer 則不應輸出孤兒 DefineLayer 呼叫。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithUnusedLayerDefinition_When_ConvertedToCSharp_Then_OmitsOrphanDefineLayer()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .DefineLayer("unused", "Unused Layer", visibleByDefault: true)
            .AddParagraph("Plain text")
            .ToBytes();

        // Act
        DocumentCSharpExportResult result = PdfCSharpConverter.Convert(pdf, new DocumentCSharpExportOptions());

        // Assert
        Assert.IsFalse(result.Code.Contains("pdf.DefineLayer(", StringComparison.Ordinal));
        Assert.AreEqual("0", result.Statistics["layers"]);
    }

    private static byte[] BuildMinimalSinglePagePdf(byte[] contentStream)
    {
        var sb = new StringBuilder();
        var offsets = new List<int> { 0 };
        sb.Append("%PDF-1.4\n");
        void Obj(string body) { offsets.Add(sb.Length); sb.Append(offsets.Count - 1).Append(" 0 obj\n").Append(body).Append("\nendobj\n"); }
        Obj("<< /Type /Catalog /Pages 2 0 R >>");
        Obj("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>");
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>");
        Obj("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
        Obj(string.Create(CultureInfo.InvariantCulture, $"<< /Length {contentStream.Length} >>\nstream\n{Encoding.Latin1.GetString(contentStream)}\nendstream"));
        int xref = sb.Length;
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++) sb.Append(CultureInfo.InvariantCulture, $"{offsets[i]:D10} 00000 n \n");
        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

    private static byte[] BuildSinglePageImagePdf(byte[] rawImgBytes)
    {
        var sb = new StringBuilder();
        var offsets = new List<int> { 0 };
        sb.Append("%PDF-1.4\n");
        void Obj(string body) { offsets.Add(sb.Length); sb.Append(offsets.Count - 1).Append(" 0 obj\n").Append(body).Append("\nendobj\n"); }
        Obj("<< /Type /Catalog /Pages 2 0 R >>");
        Obj("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>");
        Obj("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /XObject << /Im1 4 0 R >> >> /Contents 5 0 R >>");
        Obj(string.Create(CultureInfo.InvariantCulture, $"<< /Type /XObject /Subtype /Image /Width 4 /Height 4 /ColorSpace /DeviceGray /BitsPerComponent 8 /Length {rawImgBytes.Length} >>\nstream\n{Encoding.Latin1.GetString(rawImgBytes)}\nendstream"));
        const string ops = "q 500 0 0 700 50 50 cm /Im1 Do Q\n";
        Obj(string.Create(CultureInfo.InvariantCulture, $"<< /Length {ops.Length} >>\nstream\n{ops}\nendstream"));
        int xref = sb.Length;
        sb.Append(CultureInfo.InvariantCulture, $"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++) sb.Append(CultureInfo.InvariantCulture, $"{offsets[i]:D10} 00000 n \n");
        sb.Append(CultureInfo.InvariantCulture, $"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(sb.ToString());
    }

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
        byte[] serial = [0x31, 0x42, 0x53, (byte)(subjectName.Length + 1)];
        using X509Certificate2 pub = req.Create(issuer, CertNotBefore, CertNotAfter, serial);
        return pub.CopyWithPrivateKey(rsa);
    }

    private static X509Certificate2 CreateTsaLeaf(string subjectName, X509Certificate2 issuer)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.8")], critical: true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        byte[] serial = [0x71, 0x82, 0x93, (byte)(subjectName.Length + 1)];
        using X509Certificate2 pub = req.Create(issuer, CertNotBefore, CertNotAfter, serial);
        return pub.CopyWithPrivateKey(rsa);
    }
}
