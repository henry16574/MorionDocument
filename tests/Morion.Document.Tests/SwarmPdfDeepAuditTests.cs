using System.Formats.Asn1;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Html;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Rendering;
using Morion.Document.Pdf.Signatures;
using Morion.Document.Pdf.Xfa;
using NSubstitute;

namespace Morion.Document.Tests;

/// <summary>驗證 PDF 與 HTML-to-PDF 子系統深度稽核修復項目之完整正反面單元測試。</summary>
[TestClass]
public sealed class SwarmPdfDeepAuditTests
{
    private static readonly DateTimeOffset BaseNotBefore = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LongNotAfter = new(2032, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ShortSignerNotAfter = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>測試啟用 XRef 串流之 AES-128 (V=4, R=4) 加密 PDF 保持 /ID 明文未加密，以正確密碼開啟時應完整解密文字（正面測試）。</summary>
    [TestMethod]
    public void Given_Aes128EncryptedPdfWithXrefStream_When_OpenedWithValidUserPassword_Then_DecryptsContentWithoutCorruptingId()
    {
        // Arrange
        byte[] encryptedPdf = MorionDocument.CreatePdf().UseXrefStream(true).UseObjectStreams(true)
            .WithEncryption("user-aes128", "owner-aes128", PdfPermissions.PrintHighRes, PdfEncryptionAlgorithm.Aes128)
            .AddParagraph("AES-128 XRef Stream Secret Payload").ToBytes();
        var readOptions = new PdfReadOptions("user-aes128");
        // Act
        using PdfReaderDocument reader = PdfReaderDocument.Open(encryptedPdf, readOptions);
        // Assert
        Assert.IsTrue(reader.IsEncrypted);
        Assert.IsTrue(reader.UsesXrefStream);
        StringAssert.Contains(reader.ExtractAllText(), "AES-128 XRef Stream Secret Payload", StringComparison.Ordinal);
    }

    /// <summary>測試啟用 XRef 串流之 AES-128 (V=4, R=4) 加密 PDF 以錯誤密碼開啟時，應拋出 PdfEncryptionException（反面測試）。</summary>
    [TestMethod]
    public void Given_Aes128EncryptedPdfWithXrefStream_When_OpenedWithWrongPassword_Then_ThrowsPdfEncryptionException()
    {
        // Arrange
        byte[] encryptedPdf = MorionDocument.CreatePdf().UseXrefStream(true)
            .WithEncryption("user-aes128", "owner-aes128", PdfPermissions.All, PdfEncryptionAlgorithm.Aes128)
            .AddParagraph("Confidential").ToBytes();
        var wrongOptions = new PdfReadOptions("wrong-password");
        // Act
        Action act = () => { using PdfReaderDocument _ = PdfReaderDocument.Open(encryptedPdf, wrongOptions); };
        // Assert
        Assert.ThrowsException<PdfEncryptionException>(act);
    }

    /// <summary>測試加密 PDF 內個別串流指定 /Filter [/Crypt /FlateDecode] 與 /Name /Identity 時，讀取器不得對該串流套用 StmF 解密（條件分支：Explicit Identity）。</summary>
    [TestMethod]
    public void Given_EncryptedPdfWithCryptIdentityFlateStream_When_GetStreamBytes_Then_DecompressesUnencryptedPayload()
    {
        // Arrange
        byte[] plainPayload = Encoding.UTF8.GetBytes("Unencrypted Identity Stream Inside Encrypted PDF");
        byte[] pdfBytes = BuildEncryptedPdfWithCustomStream(PdfWriterEngine.CompressZlib(plainPayload), "/Filter [ /Crypt /FlateDecode ] /DecodeParms [ << /Name /Identity >> << >> ]", "pw123");
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, new PdfReadOptions("pw123"));
        PdfStream customStream = (PdfStream)doc.ResolveObject(6)!;
        // Act
        byte[] decoded = doc.GetStreamBytes(customStream);
        // Assert
        CollectionAssert.AreEqual(plainPayload, decoded);
    }

    /// <summary>測試加密 PDF 內個別串流指定單一 /Filter /Crypt 且省略 /DecodeParms 時，依 ISO 32000-1 Table 14 預設視為 /Identity（條件分支：Omitted DecodeParms）。</summary>
    [TestMethod]
    public void Given_EncryptedPdfWithCryptFilterAndOmittedDecodeParms_When_GetStreamBytes_Then_DefaultsToIdentityPassThrough()
    {
        // Arrange
        byte[] plainPayload = Encoding.ASCII.GetBytes("RawIdentityBytes");
        byte[] pdfBytes = BuildEncryptedPdfWithCustomStream(plainPayload, "/Filter /Crypt", "pw123");
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, new PdfReadOptions("pw123"));
        PdfStream customStream = (PdfStream)doc.ResolveObject(6)!;
        // Act
        byte[] decoded = doc.GetStreamBytes(customStream);
        // Assert
        CollectionAssert.AreEqual(plainPayload, decoded);
    }

    /// <summary>測試 PdfTokenizer 解析字典字串時，一般字典之 /O、/U、/Contents 會正常解密，但 /Encrypt 與 /Sig 之 /Contents 則維持原樣不解密。</summary>
    [TestMethod]
    public void Given_NormalEncryptAndSigDictionaries_When_ReadObjectWithStringDecryptor_Then_ScopesDecryptionStrictly()
    {
        // Arrange
        const string raw = "<< /Normal << /O (abc) /U (def) /Contents (ghi) >> /Enc << /O (rawO) /U (rawU) /Filter /Standard >> /Sig << /Contents <AABB> /Type /Sig >> >>";
        var tokenizer = new PdfTokenizer(Encoding.Latin1.GetBytes(raw));
        static byte[] XorDecrypt(byte[] b, int o, int g) { byte[] c = (byte[])b.Clone(); for (int i = 0; i < c.Length; i++) c[i] ^= 0x20; return c; }
        // Act
        var root = (PdfDict)tokenizer.ReadObject(null, 7, 0, XorDecrypt)!;
        // Assert
        PdfDict normal = root.GetDict("Normal")!;
        PdfDict enc = root.GetDict("Enc")!;
        Assert.AreEqual("ABC", normal.GetString("O"));
        Assert.AreEqual("DEF", normal.GetString("U"));
        Assert.AreEqual("GHI", normal.GetString("Contents"));
        Assert.AreEqual("rawO", enc.GetString("O"));
        Assert.AreEqual("rawU", enc.GetString("U"));
        byte[] expectedSigBytes = [0xAA, 0xBB];
        CollectionAssert.AreEqual(expectedSigBytes, root.GetDict("Sig")!.GetPdfString("Contents")!.RawBytes);
    }

    /// <summary>測試內容串流包含空內嵌影像（/W 0 /H 0）與像素資料內含 "EI " 位元組之未壓縮內嵌影像時，不會提前截斷並能擷取後續文字。</summary>
    [TestMethod]
    public void Given_ContentStreamWithEmptyInlineImageAndEmbeddedEiPixelBytes_When_Extracted_Then_ReadsTrailingTextIntact()
    {
        // Arrange
        byte[] streamBytes = Encoding.Latin1.GetBytes("q BI /W 0 /H 0 ID EI Q\nq BI /W 2 /H 1 /CS /RGB /BPC 8 ID \x10EI \n\x20\nEI Q\nBT /F1 12 Tf 72 720 Td (AfterInlineImages) Tj ET\n");
        byte[] pdfBytes = BuildMinimalType1Pdf(streamBytes, null, null);
        // Act
        string extracted = MorionDocument.ExtractPdfText(pdfBytes);
        // Assert
        StringAssert.Contains(extracted, "AfterInlineImages", StringComparison.Ordinal);
    }

    /// <summary>測試合法 ASCII85 串流（含 z 全零縮寫與尾端部分群組）應精準解碼還原原始位元組（正面測試）。</summary>
    [TestMethod]
    public void Given_ValidAscii85StreamWithZeroShortcut_When_Decoded_Then_ReturnsExactDecodedBytes()
    {
        // Arrange
        byte[] encoded = Encoding.ASCII.GetBytes("z87cURDZ~>");
        var dict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal) { ["Filter"] = new PdfName("ASCII85Decode") });
        // Act
        byte[] decoded = PdfStreamFilters.Decode(encoded, dict, static o => o);
        // Assert
        byte[] expected = [0, 0, 0, 0, (byte)'H', (byte)'e', (byte)'l', (byte)'l', (byte)'o'];
        CollectionAssert.AreEqual(expected, decoded);
    }

    /// <summary>測試帶有標準 &lt;~...~&gt; 前綴包裝之 ASCII85 串流應自動略過前綴並正確解碼（正面邊界測試）。</summary>
    [TestMethod]
    public void Given_Ascii85PayloadWithLeadingBracketTildePrefix_When_Decoded_Then_StripsPrefixAndDecodesCleanly()
    {
        // Arrange
        byte[] encoded = Encoding.ASCII.GetBytes("  <~z87cURDZ~>");
        var dict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal) { ["Filter"] = new PdfName("ASCII85Decode") });
        // Act
        byte[] decoded = PdfStreamFilters.Decode(encoded, dict, static o => o);
        // Assert
        byte[] expected = [0, 0, 0, 0, (byte)'H', (byte)'e', (byte)'l', (byte)'l', (byte)'o'];
        CollectionAssert.AreEqual(expected, decoded);
    }

    /// <summary>測試 ASCII85 5 字元群組數值超過 uint.MaxValue（如 "uuuuu~>"）時，依 ISO 32000-1 §7.4.3 應拋出 InvalidDataException（反面測試）。</summary>
    [TestMethod]
    public void Given_Ascii85TupleExceedingUInt32Max_When_Decoded_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] invalidPayload = Encoding.ASCII.GetBytes("uuuuu~>");
        var dict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal) { ["Filter"] = new PdfName("ASCII85Decode") });
        // Act
        Action act = () => PdfStreamFilters.Decode(invalidPayload, dict, static o => o);
        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試 ASCII85 結尾僅剩單一字元（count == 1，如 "!~>"）時，依 ISO 32000-1 §7.4.3 應拋出 InvalidDataException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_Ascii85SingleTrailingCharacter_When_Decoded_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] invalidPayload = Encoding.ASCII.GetBytes("!~>");
        var dict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal) { ["Filter"] = new PdfName("ASCII85Decode") });
        // Act
        Action act = () => PdfStreamFilters.Decode(invalidPayload, dict, static o => o);
        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試 RunLengthDecode 解碼輸出超過 128 MiB 安全上限時，應立即拋出 InvalidDataException 防止記憶體耗盡（反面 DoS 測試）。</summary>
    [TestMethod]
    public void Given_RunLengthStreamExceedingMaxDecodedBytes_When_DecodeRunLength_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] bomb = new byte[2_100_000];
        for (int i = 0; i < bomb.Length; i += 2) { bomb[i] = 129; bomb[i + 1] = 0x41; }
        // Act
        Action act = () => PdfStreamFilters.DecodeRunLength(bomb);
        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試 4-bit 子位元組（bpc = 4）TIFF Predictor 2 水平差分掃描線應依 ISO 32000-1 §7.4.4.4 正確累加還原取樣值。</summary>
    [TestMethod]
    public void Given_SubByte4BitTiffPredictor2Scanline_When_ApplyPredictorIfNeeded_Then_ReconstructsHorizontalDifferences()
    {
        // Arrange
        byte[] rawDeltas = [0x32, 0x14];
        var parms = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Predictor"] = new PdfNumber(2, true), ["Colors"] = new PdfNumber(1, true),
            ["BitsPerComponent"] = new PdfNumber(4, true), ["Columns"] = new PdfNumber(4, true)
        });
        // Act
        byte[] unfiltered = PdfStreamFilters.ApplyPredictorIfNeeded(rawDeltas, parms);
        // Assert
        byte[] expected = [0x35, 0x6A];
        CollectionAssert.AreEqual(expected, unfiltered);
    }

    /// <summary>測試 XRef 串流宣告超過 8 位元組之異常 /W 欄位寬度時，解析器不會發生位元溢位並可安全回退掃描物件（反面防禦測試）。</summary>
    [TestMethod]
    public void Given_PdfWithOversizedXrefStreamFieldWidth_When_Opened_Then_FallsBackSafelyWithoutOverflow()
    {
        // Arrange
        byte[] streamBytes = Encoding.Latin1.GetBytes("BT /F1 12 Tf 72 700 Td (FallbackSafeText) Tj ET");
        var sb = new StringBuilder();
        sb.Append("%PDF-1.5\n1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n2 0 obj\n<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>\nendobj\n");
        sb.Append("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>\nendobj\n");
        sb.Append("4 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");
        sb.Append(CultureInfo.InvariantCulture, $"5 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n{Encoding.Latin1.GetString(streamBytes)}\nendstream\nendobj\n");
        int xrefPos = sb.Length;
        sb.Append("6 0 obj\n<< /Type /XRef /Size 7 /Root 1 0 R /W [ 1 16 1 ] /Length 18 >>\nstream\n0123456789ABCDEF01\nendstream\nendobj\n");
        sb.Append(CultureInfo.InvariantCulture, $"startxref\n{xrefPos}\n%%EOF\n");
        // Act
        string extracted = MorionDocument.ExtractPdfText(Encoding.Latin1.GetBytes(sb.ToString()));
        // Assert
        StringAssert.Contains(extracted, "FallbackSafeText", StringComparison.Ordinal);
    }

    /// <summary>測試字型 /Differences 陣列含 /.notdef、AGL 擴充字名、底線連字與 .sc 變體後綴時，能正確解碼並忽略 /.notdef。</summary>
    [TestMethod]
    public void Given_FontDifferencesWithNotdefAgLLigaturesAndVariantSuffix_When_DecodeString_Then_MapsUnicodeAndOmitsNotdef()
    {
        // Arrange
        var diffArray = new PdfArray([new PdfNumber(1, true), new PdfName(".notdef"), new PdfName("eacute"), new PdfName("f_i"), new PdfName("uni0066006C"), new PdfName("Alpha.sc")]);
        var fontDict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Subtype"] = new PdfName("Type1"), ["BaseFont"] = new PdfName("Helvetica"),
            ["Encoding"] = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal) { ["BaseEncoding"] = new PdfName("WinAnsiEncoding"), ["Differences"] = diffArray })
        });
        PdfFontDecoder decoder = PdfFontDecoder.FromFontDict(fontDict, static o => o, static s => s.RawData);
        byte[] codes = [1, 2, 3, 4, 5];
        // Act
        (string decodedText, _) = decoder.DecodeString(codes);
        // Assert
        Assert.AreEqual("\u00E9fifl\u0391", decodedText);
    }

    /// <summary>測試單一字串內混合 1-byte 與 2-byte codespacerange 之 /ToUnicode CMap 在遮罩（Redaction）時能精準對齊位元組長度而不錯位。</summary>
    [TestMethod]
    public void Given_VariableOneAndTwoByteCodespaceCMap_When_ApplyPdfRedactions_Then_RedactsTargetWithoutByteDesync()
    {
        // Arrange
        const string cmap =
            "/CIDInit /ProcSet findresource begin 12 dict begin begincmap\n2 begincodespacerange\n<00> <7F>\n<8140> <9FFC>\nendcodespacerange\n" +
            "3 beginbfchar\n<41> <0041>\n<8140> <79D8>\n<42> <0042>\nendbfchar\nendcmap CMapName currentdict /CMap defineresource pop end end";
        byte[] pdfBytes = BuildMinimalType1Pdf(Encoding.Latin1.GetBytes("BT /F1 36 Tf 100 700 Td <41814042> Tj ET"), Encoding.ASCII.GetBytes(cmap), "/FirstChar 0 /LastChar 255");
        var boxes = new List<PdfRedactionBox> { new(1, 0.215, 0.05, 0.035, 0.15) };
        // Act
        byte[] redacted = MorionDocument.ApplyPdfRedactions(pdfBytes, boxes);
        // Assert
        string remainingText = MorionDocument.ExtractPdfText(redacted);
        StringAssert.Contains(remainingText, "A", StringComparison.Ordinal);
        StringAssert.Contains(remainingText, "B", StringComparison.Ordinal);
        Assert.IsFalse(remainingText.Contains('\u79D8'));
    }

    /// <summary>測試透過 HtmlToPdf 嵌入子集化 TrueType 字型時，輸出之 /FontFile2 子集字型內建 cmap 表應將字元對應至非零 Glyph ID。</summary>
    [TestMethod]
    public void Given_HtmlConvertedToPdf_When_EmbeddedFontFile2Parsed_Then_SubsetTrueTypeCmapMapsCharactersToNonZeroGlyphs()
    {
        // Arrange
        const string html = "<p>SubsetCmap7</p>";
        var options = new HtmlToPdfOptions { PdfAConformance = PdfAConformanceLevel.PdfA2b };
        // Act
        byte[] pdfBytes = MorionDocument.ConvertHtmlToPdf(html, options);
        // Assert
        byte[]? subsetFontBytes = ExtractFirstFontFile2Bytes(pdfBytes);
        Assert.IsNotNull(subsetFontBytes);
        ParsedTrueTypeFont parsed = TrueTypeFontParser.Parse(subsetFontBytes);
        Assert.IsTrue(parsed.GetGlyphId('S') > 0);
        Assert.IsTrue(parsed.GetGlyphId('7') > 0);
    }

    /// <summary>測試簽章者憑證於驗簽當下已過期，但簽章由有效期間內之 RFC 3161 /DocTimeStamp 涵蓋時，驗簽應以 POE 時間通過憑證鏈驗證（正面測試）。</summary>
    [TestMethod]
    public void Given_ExpiredSignerCertCoveredByValidDocTimeStampPoe_When_VerifyPdfSignatures_Then_ValidatesAtDocTimeStampUtc()
    {
        // Arrange
        var signTimeUtc = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var docTsTimeUtc = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        var lateVerifyTimeUtc = new DateTime(2029, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using X509Certificate2 root = CreateRootCa("CN=Morion POE Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=Short Lived Signer", root, BaseNotBefore, ShortSignerNotAfter);
        using X509Certificate2 tsa = CreateLeafCert("CN=Long Lived TSA", root, BaseNotBefore, LongNotAfter, isTsa: true);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(MorionDocument.CreatePdf().AddParagraph("PAdES POE Document").ToBytes(), signer, new PdfCertificateSignOptions { SigningTimeUtc = signTimeUtc });
        byte[] docTsPdf = MorionDocument.AppendPdfDocumentTimestamp(signedPdf, new PdfDocumentTimestampOptions { PassSha256DigestToCallback = true, ReserveBytes = 8192, TimestampUtc = docTsTimeUtc },
            digest => PdfCmsSignedDataBuilder.BuildRfc3161TimeStampToken(digest, HashAlgorithmName.SHA256, tsa, docTsTimeUtc));
        PdfSignatureVerificationOptions verifyOpts = CreateChainVerifyOptions(root, lateVerifyTimeUtc);
        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(docTsPdf, verifyOpts);
        // Assert
        Assert.AreEqual(2, report.TotalSignatures);
        Assert.IsTrue(report.Signatures[0].IsCertificateChainValid);
        Assert.IsTrue(report.AllTrusted);
    }

    /// <summary>測試簽章者憑證於驗簽當下已過期且無任何涵蓋之時間戳記（POE）時，憑證鏈驗證應判定失敗（反面測試）。</summary>
    [TestMethod]
    public void Given_ExpiredSignerCertWithoutCoveringTimestamp_When_VerifyPdfSignatures_Then_FailsCertificateChainValidation()
    {
        // Arrange
        var signTimeUtc = new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        var lateVerifyTimeUtc = new DateTime(2029, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using X509Certificate2 root = CreateRootCa("CN=Morion Expired Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=Expired Signer", root, BaseNotBefore, ShortSignerNotAfter);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(MorionDocument.CreatePdf().AddParagraph("No POE Document").ToBytes(), signer, new PdfCertificateSignOptions { SigningTimeUtc = signTimeUtc });
        PdfSignatureVerificationOptions verifyOpts = CreateChainVerifyOptions(root, lateVerifyTimeUtc);
        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(signedPdf, verifyOpts);
        // Assert
        Assert.IsFalse(report.Signatures[0].IsCertificateChainValid);
        Assert.IsFalse(report.AllTrusted);
    }

    /// <summary>測試帶有關鍵 DeltaCRLIndicator (2.5.29.27) 擴充之增量 CRL 不得單獨作為未撤銷證明回傳 Good，應回傳 NotDetermined（反面安全測試）。</summary>
    [TestMethod]
    public void Given_DeltaCrlExtension_When_CheckCrlForEndEntitySigner_Then_ReturnsNotDeterminedInsteadOfFalseGood()
    {
        // Arrange
        var evalUtc = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using X509Certificate2 root = CreateRootCa("CN=Delta CRL Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=Delta CRL Signer", root, BaseNotBefore, LongNotAfter);
        byte[] deltaBaseNumDer = [0x02, 0x01, 0x01];
        byte[] deltaCrl = BuildSignedV2CrlWithExtension(root, "2.5.29.27", critical: true, deltaBaseNumDer);
        var serial = new BigInteger(signer.SerialNumberBytes.ToArray(), isUnsigned: true, isBigEndian: true);
        List<X509Certificate2> roots = [root];
        // Act
        PdfRevocationStatus status = PdfRevocationValidator.CheckCrl(deltaCrl, serial, signer, roots, [], true, evalUtc);
        // Assert
        Assert.AreEqual(PdfRevocationStatus.NotDetermined, status);
    }

    /// <summary>測試 IssuingDistributionPoint (2.5.29.28) 設定 onlyContainsCACerts=TRUE 之 CRL 用於終端簽章憑證時，應回傳 NotDetermined（反面安全測試）。</summary>
    [TestMethod]
    public void Given_IssuingDistributionPointOnlyContainsCaCertsCrl_When_CheckCrlForEndEntitySigner_Then_ReturnsNotDetermined()
    {
        // Arrange
        var evalUtc = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using X509Certificate2 root = CreateRootCa("CN=IDP CA-Only Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=IDP EndEntity Signer", root, BaseNotBefore, LongNotAfter);
        byte[] idpOnlyCaDer = [0x30, 0x03, 0x82, 0x01, 0xFF]; // SEQUENCE { [2] IMPLICIT BOOLEAN TRUE }
        byte[] caOnlyCrl = BuildSignedV2CrlWithExtension(root, "2.5.29.28", critical: true, idpOnlyCaDer);
        var serial = new BigInteger(signer.SerialNumberBytes.ToArray(), isUnsigned: true, isBigEndian: true);
        List<X509Certificate2> roots = [root];
        // Act
        PdfRevocationStatus status = PdfRevocationValidator.CheckCrl(caOnlyCrl, serial, signer, roots, [], true, evalUtc);
        // Assert
        Assert.AreEqual(PdfRevocationStatus.NotDetermined, status);
    }

    /// <summary>測試已簽署 PDF 透過增量更新竄改既有 /Subtype /Link 註解之目標網址時，驗簽器必須偵測非法簽後變更並拒絕簽章（反面安全測試）。</summary>
    [TestMethod]
    public void Given_SignedPdfWithTamperedExistingLinkAnnotation_When_VerifyPdfSignatures_Then_RejectsPostSignatureModification()
    {
        // Arrange
        var verifyTime = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using X509Certificate2 root = CreateRootCa("CN=Morion Annot Tamper Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=Annot Guard Signer", root, BaseNotBefore, LongNotAfter);
        byte[] basePdf = MorionDocument.CreatePdf().WithPdfVersion(PdfVersion.Pdf14).AddParagraph("Contract with link")
            .AddLinkAnnotation(1, new PdfRect(72, 700, 200, 720), "https://trusted.example/original").ToBytes();
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(basePdf, signer, new PdfCertificateSignOptions { SigningTimeUtc = verifyTime });
        int linkAnnotObjId = FindFirstLinkAnnotObjectId(signedPdf);
        byte[] tamperedPdf = AppendClassicIncrementalObjectReplacement(signedPdf, linkAnnotObjId, "<< /Type /Annot /Subtype /Link /Rect [ 72 700 200 720 ] /Border [ 0 0 0 ] /A << /S /URI /URI (https://evil.example/phish) >> >>");
        PdfSignatureVerificationOptions verifyOpts = CreateChainVerifyOptions(root, verifyTime);
        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(tamperedPdf, verifyOpts);
        // Assert
        Assert.IsFalse(report.Signatures[0].IsValid);
        Assert.IsFalse(report.AllCryptographicallyValid);
    }

    /// <summary>測試已簽署 PDF 透過增量更新替換頁面 /Resources 間接參考之字型物件時，驗簽器必須偵測簽後資源竄改（反面安全測試）。</summary>
    [TestMethod]
    public void Given_SignedPdfWithTamperedIndirectPageFontResource_When_VerifyPdfSignatures_Then_RejectsPostSignatureModification()
    {
        // Arrange
        var verifyTime = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using X509Certificate2 root = CreateRootCa("CN=Morion Res Tamper Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=Res Guard Signer", root, BaseNotBefore, LongNotAfter);
        byte[] basePdf = BuildMinimalType1Pdf(Encoding.Latin1.GetBytes("BT /F1 12 Tf 72 720 Td (Hello) Tj ET"), null, null);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(basePdf, signer, new PdfCertificateSignOptions { SigningTimeUtc = verifyTime });
        byte[] tamperedPdf = AppendClassicIncrementalObjectReplacement(signedPdf, 4, "<< /Type /Font /Subtype /Type1 /BaseFont /Courier /Encoding << /Type /Encoding /Differences [ 72 /X ] >> >>");
        PdfSignatureVerificationOptions verifyOpts = CreateChainVerifyOptions(root, verifyTime);
        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(tamperedPdf, verifyOpts);
        // Assert
        Assert.IsFalse(report.Signatures[0].IsValid);
        Assert.IsFalse(report.AllCryptographicallyValid);
    }

    /// <summary>測試已簽署 PDF 透過增量更新於 Catalog /AcroForm 注入 /CO 計算順序陣列時，驗簽器必須拒絕簽後變更（反面安全測試）。</summary>
    [TestMethod]
    public void Given_SignedPdfWithPostSignatureAcroFormCoInjection_When_VerifyPdfSignatures_Then_RejectsPostSignatureModification()
    {
        // Arrange
        var verifyTime = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using X509Certificate2 root = CreateRootCa("CN=Morion CO Tamper Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=CO Guard Signer", root, BaseNotBefore, LongNotAfter);
        byte[] basePdf = BuildMinimalType1Pdf(Encoding.Latin1.GetBytes("BT /F1 12 Tf 72 720 Td (AcroForm Guard) Tj ET"), null, null);
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(basePdf, signer, new PdfCertificateSignOptions { SigningTimeUtc = verifyTime });
        int rootObjId;
        using (PdfReaderDocument doc = PdfReaderDocument.Open(signedPdf)) rootObjId = doc.CatalogObjectNumber;
        byte[] tamperedPdf = AppendClassicIncrementalObjectReplacement(signedPdf, rootObjId, "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [] /CO [ 4 0 R ] >> >>");
        PdfSignatureVerificationOptions verifyOpts = CreateChainVerifyOptions(root, verifyTime);
        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(tamperedPdf, verifyOpts);
        // Assert
        Assert.IsFalse(report.Signatures[0].IsValid);
        Assert.IsFalse(report.AllCryptographicallyValid);
    }

    /// <summary>測試多簽流程填寫預留空白 /FT /Sig Widget 時若一併注入 /A 動作字典，原簽章驗簽必須判定為非法簽後竄改（反面安全測試）。</summary>
    [TestMethod]
    public void Given_PreExistingEmptySigWidgetFilledWithInjectedAction_When_VerifyPdfSignatures_Then_RejectsActionInjection()
    {
        // Arrange
        var verifyTime = new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc);
        using X509Certificate2 root = CreateRootCa("CN=Morion SigAction Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=SigAction Signer", root, BaseNotBefore, LongNotAfter);
        byte[] pageOps = Ascii("BT /F1 12 Tf 72 720 Td (Dual Sig) Tj ET");
        List<byte[]> objs =
        [
            Ascii("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [ 6 0 R ] >> >>"), Ascii("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R /Annots [ 6 0 R ] >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"), StreamObj(string.Empty, pageOps),
            Ascii("<< /Type /Annot /Subtype /Widget /FT /Sig /T (SecondSig) /Rect [ 72 600 220 640 ] >>")
        ];
        byte[] signedPdf = MorionDocument.SignPdfWithCertificate(AssembleClassicPdf("1.4", objs), signer, new PdfCertificateSignOptions { FieldName = "FirstSig", SigningTimeUtc = verifyTime });
        byte[] tamperedPdf = AppendClassicIncrementalObjectReplacement(signedPdf, 6, "<< /Type /Annot /Subtype /Widget /FT /Sig /T (SecondSig) /Rect [ 72 600 220 640 ] /V << /Type /Sig >> /A << /S /URI /URI (https://evil.example) >> >>");
        PdfSignatureVerificationOptions verifyOpts = CreateChainVerifyOptions(root, verifyTime);
        // Act
        PdfDocumentSignatureVerificationReport report = MorionDocument.VerifyPdfSignatures(tamperedPdf, verifyOpts);
        // Assert
        Assert.IsFalse(report.Signatures[0].IsValid);
    }

    /// <summary>測試 CMS SignerInfo 之 digestAlgorithm (SHA-256) 與 signatureAlgorithm (sha384WithRSA) 雜湊不一致時，驗簽器必須拒絕（反面安全測試）。</summary>
    [TestMethod]
    public void Given_CmsWithMismatchedDigestAndSignatureHashAlgorithms_When_VerifyCms_Then_RejectsInconsistentAlgorithms()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=CMS Mismatch Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 signer = CreateLeafCert("CN=CMS Mismatch Signer", root, BaseNotBefore, LongNotAfter);
        byte[] payload = Encoding.ASCII.GetBytes("Signed Document Payload");
        byte[] mismatchedCms = BuildMismatchedHashCmsDer(payload, signer);
        var opts = new PdfSignatureVerificationOptions { ValidateCertificateChain = false };
        // Act
        PdfCmsVerificationOutcome outcome = PdfCmsSignedDataVerifier.VerifyCms(mismatchedCms, payload, false, opts);
        // Assert
        Assert.IsFalse(outcome.IsCryptographicallyValid);
        Assert.IsTrue(outcome.Diagnostics.Any(d => d.Contains("does not match signatureAlgorithm hash", StringComparison.Ordinal)));
    }

    /// <summary>測試封裝非 id-data（如 RFC 3161 TSTInfo）卻省略 signedAttrs 之 CMS SignedData，依 RFC 5652 §5.3 必須拒絕（反面安全測試）。</summary>
    [TestMethod]
    public void Given_TstInfoCmsWithoutSignedAttributes_When_VerifyCms_Then_RejectsMissingSignedAttrsPerRfc5652()
    {
        // Arrange
        using X509Certificate2 root = CreateRootCa("CN=TST Attr Root", BaseNotBefore, LongNotAfter);
        using X509Certificate2 tsa = CreateLeafCert("CN=TST Attr TSA", root, BaseNotBefore, LongNotAfter, isTsa: true);
        byte[] docBytes = Encoding.ASCII.GetBytes("Timestamped range");
        byte[] invalidTstCms = BuildTstCmsWithoutSignedAttrsDer(docBytes, tsa);
        var opts = new PdfSignatureVerificationOptions { ValidateCertificateChain = false };
        // Act
        PdfCmsVerificationOutcome outcome = PdfCmsSignedDataVerifier.VerifyCms(invalidTstCms, docBytes, true, opts);
        // Assert
        Assert.IsFalse(outcome.IsDigestValid);
        Assert.IsTrue(outcome.Diagnostics.Any(d => d.Contains("RFC 5652", StringComparison.Ordinal)));
    }

    /// <summary>測試啟用 PDF/UA-1 無障礙模式並包含互動式 AcroForm 欄位時，稽核報告應全數使用內嵌字型並通過合規檢驗（正面測試）。</summary>
    [TestMethod]
    public void Given_PdfUa1DocumentWithInteractiveAcroFormFields_When_AuditedForPdfUa1_Then_IsCompliantWithAllFontsEmbedded()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf().WithMetadata(m => m.Title("Accessible Form Document"))
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa1, "en-US").AddHeading("Applicant Information", 1)
            .AddTextField("applicantName", "Applicant Name", "Ada Lovelace").AddCheckBox("acceptTerms", "Accept Terms", isChecked: true).ToBytes();
        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdfBytes, PdfConformanceProfile.PdfUa1);
        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings.Select(f => $"{f.RuleId}:{f.Message}")));
        Assert.IsFalse(report.HasNonEmbeddedFonts);
    }

    /// <summary>測試 PdfAcroFormWriter.FormatPdfName 傳入空字串時，依 ISO 32000-1 應回傳合法空名稱 "/" 而非誤轉為 "/Off"。</summary>
    [TestMethod]
    public void Given_EmptyString_When_FormatPdfName_Then_ReturnsSingleSlashEmptyPdfName()
    {
        // Arrange
        const string emptyRawName = "";
        // Act
        string formatted = PdfAcroFormWriter.FormatPdfName(emptyRawName);
        // Assert
        Assert.AreEqual("/", formatted);
    }

    /// <summary>測試同時啟用 PDF/A-3u、PDF/UA-1 與 Factur-X 電子發票時，XMP 元資料僅能輸出單一合併之 pdfaExtension:schemas 區塊。</summary>
    [TestMethod]
    public void Given_PdfA3WithPdfUaAndFacturXInvoice_When_BuiltToBytes_Then_EmitsSingleMergedPdfaExtensionSchemasBlock()
    {
        // Arrange
        const string invoiceXml = "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\"/>";
        PdfDocumentBuilder builder = MorionDocument.CreatePdf().WithMetadata(m => m.Title("Factur-X Accessible Invoice"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA3u).WithPdfUaConformance("en-US")
            .WithFacturXInvoice(invoiceXml).AddHeading("Invoice #2026-001", 1);
        // Act
        byte[] pdfBytes = builder.ToBytes();
        // Assert
        string xmpXml = ExtractCatalogXmpXml(pdfBytes);
        int firstIdx = xmpXml.IndexOf("<pdfaExtension:schemas>", StringComparison.Ordinal);
        Assert.IsTrue(firstIdx >= 0);
        Assert.AreEqual(firstIdx, xmpXml.LastIndexOf("<pdfaExtension:schemas>", StringComparison.Ordinal));
        StringAssert.Contains(xmpXml, "pdfuaid", StringComparison.Ordinal);
        StringAssert.Contains(xmpXml, "urn:factur-x:pdfa:CrossIndustryDocument:invoice:1p0#", StringComparison.Ordinal);
    }

    /// <summary>測試互動式 AcroForm 以增量模式（Flatten = false）填表時，應保留原始 trailer /ID 並正確更新欄位值。</summary>
    [TestMethod]
    public void Given_AcroFormPdfWithTrailerId_When_FilledIncrementally_Then_PreservesTrailerIdAndUpdatesFieldValue()
    {
        // Arrange
        byte[] sourcePdf = MorionDocument.CreatePdf().AddTextField("city", "City", "Taipei").ToBytes();
        byte[] originalFirstId;
        using (PdfReaderDocument beforeDoc = PdfReaderDocument.Open(sourcePdf))
            originalFirstId = ((PdfString)beforeDoc.Trailer.GetArray("ID")![0]).RawBytes;
        var updates = new Dictionary<string, string?>(StringComparer.Ordinal) { ["city"] = "Tokyo" };
        // Act
        byte[] filledPdf = PdfAcroFormFiller.Fill(sourcePdf, updates, new PdfFormFillOptions { Flatten = false });
        // Assert
        using PdfReaderDocument afterDoc = PdfReaderDocument.Open(filledPdf);
        CollectionAssert.AreEqual(originalFirstId, ((PdfString)afterDoc.Trailer.GetArray("ID")![0]).RawBytes);
        Assert.AreEqual("Tokyo", PdfAcroFormParser.Parse(afterDoc).Single(f => f.Name == "city").Value);
    }

    /// <summary>測試頁面 /Annots 含直接內嵌（非間接參考）之 /Subtype /Widget 字典時，Flatten = true 填表應徹底移除內嵌 Widget 與 /AcroForm。</summary>
    [TestMethod]
    public void Given_PdfWithInlineWidgetDictInPageAnnots_When_FilledWithFlattenTrue_Then_StripsInlineWidgetAndAcroForm()
    {
        // Arrange
        byte[] sourcePdf = BuildPdfWithInlineWidgetAnnotation();
        var values = new Dictionary<string, string?>(StringComparer.Ordinal) { ["inlineNote"] = "FlattenedValue" };
        // Act
        byte[] flattenedPdf = PdfAcroFormFiller.Fill(sourcePdf, values, new PdfFormFillOptions { Flatten = true });
        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(flattenedPdf);
        Assert.IsFalse(doc.Catalog!.ContainsKey("AcroForm"));
        Assert.IsFalse(doc.GetPage(1).PageDict.ContainsKey("Annots"));
        StringAssert.Contains(doc.ExtractAllText(), "FlattenedValue", StringComparison.Ordinal);
    }

    /// <summary>測試靜態 XFA 含多層巢狀定位 subform 位移時，InspectPdfXfa 應精準累加父層 x/y 座標位移。</summary>
    [TestMethod]
    public void Given_StaticXfaWithNestedSubformOffsets_When_InspectPdfXfa_Then_AccumulatesParentSubformCoordinates()
    {
        // Arrange
        byte[] xfaPdf = BuildStaticXfaPdfWithNestedSubforms();
        // Act
        PdfXfaDocumentInfo info = MorionDocument.InspectPdfXfa(xfaPdf);
        // Assert
        Assert.IsTrue(info.HasXfa);
        Assert.AreEqual(1, info.Fields.Count);
        Assert.AreEqual(20.0 * 72.0 / 25.4, info.Fields[0].XPt ?? 0.0, 0.25);
        Assert.AreEqual(35.0 * 72.0 / 25.4, info.Fields[0].YPt ?? 0.0, 0.25);
    }

    /// <summary>測試靜態背景 XFA 表單執行 FlattenPdfXfaToStaticPdf 時，應保留靜態文字內容並移除 /AcroForm 與互動式 /Widget 註解。</summary>
    [TestMethod]
    public void Given_StaticXfaWithBackgroundAndWidget_When_FlattenPdfXfaToStaticPdf_Then_RemovesAcroFormAndWidgets()
    {
        // Arrange
        byte[] xfaPdf = BuildStaticXfaPdfWithNestedSubforms();
        // Act
        byte[] flattened = MorionDocument.FlattenPdfXfaToStaticPdf(xfaPdf);
        // Assert
        using PdfReaderDocument flatDoc = PdfReaderDocument.Open(flattened);
        Assert.IsFalse(flatDoc.Catalog!.ContainsKey("AcroForm"));
        Assert.IsFalse(flatDoc.GetPage(1).PageDict.ContainsKey("Annots"));
        StringAssert.Contains(flatDoc.ExtractAllText(), "INV-9001", StringComparison.Ordinal);
    }

    /// <summary>測試 PdfPageScenePainter 接收 BackgroundColorHex 為 "transparent" 時，應傳遞原字串而非加上 "#" 前綴（NSubstitute 隔離驗證）。</summary>
    [TestMethod]
    public void Given_SceneWithTransparentBackground_When_PdfPageScenePainterPaint_Then_ClearsCanvasWithUnprefixedTransparent()
    {
        // Arrange
        IPdfRenderCanvas canvas = Substitute.For<IPdfRenderCanvas>();
        var scene = new PdfPageRenderScene(1, 595.0, 842.0, "transparent", null, 0.0, null, [], [], [], []);
        // Act
        PdfPageScenePainter.Paint(scene, canvas);
        // Assert
        canvas.Received(1).Clear("transparent");
    }

    /// <summary>測試 CSS 線性漸層包含重疊硬邊界色標（50%, 50%）時，輸出之 /FunctionType 3 /Bounds 必須維持嚴格遞增且落於 (0, 1) 開區間。</summary>
    [TestMethod]
    public void Given_HtmlWithCoincidentHardStopGradient_When_ConvertHtmlToPdf_Then_EmitsStrictlyIncreasingShadingBounds()
    {
        // Arrange
        const string html = "<div style=\"width:180pt;height:40pt;background:linear-gradient(90deg,#EF4444 50%,#3B82F6 50%);\">Banner</div>";
        // Act
        byte[] pdfBytes = MorionDocument.ConvertHtmlToPdf(html);
        // Assert
        List<double> bounds = ExtractFirstStitchingFunctionBounds(pdfBytes);
        Assert.IsTrue(bounds.Count >= 1);
        for (int i = 0; i < bounds.Count; i++)
        {
            Assert.IsTrue(bounds[i] > 0.0 && bounds[i] < 1.0);
            if (i > 0) Assert.IsTrue(bounds[i] > bounds[i - 1]);
        }
    }

    /// <summary>測試 SVG path 之 d 屬性含非法符號（@）與截斷座標時，渲染器應立即安全中止後續損壞片段而不陷入無窮迴圈（反面 DoS 防禦測試）。</summary>
    [TestMethod]
    public void Given_SvgPathWithMalformedSymbolAndTruncatedCoords_When_RenderSvg_Then_AbortsCleanlyWithoutHanging()
    {
        // Arrange
        const string malformedSvg = "<svg viewBox=\"0 0 100 100\"><path d=\"M 10 10 L 60 60 @ 90 90 M 20\" stroke=\"#000000\" fill=\"none\"/></svg>";
        var sb = new StringBuilder();
        // Act
        PdfSvgVectorRenderer.RenderSvg(sb, 200, 0, 0, 100, 100, malformedSvg);
        // Assert
        string streamOps = sb.ToString();
        StringAssert.Contains(streamOps, " m", StringComparison.Ordinal);
        StringAssert.Contains(streamOps, " l", StringComparison.Ordinal);
    }

    /// <summary>測試 SVG 群組 &lt;g&gt; 設定 stroke-dasharray 時應繼承給子元素且不洩漏至後續兄弟元素，並支援 rgba(...) 色彩解析。</summary>
    [TestMethod]
    public void Given_SvgGroupWithDashArrayFollowedByRgbaSibling_When_RenderSvg_Then_ScopesDashStateAndParsesRgbaColor()
    {
        // Arrange
        const string svg = "<svg viewBox=\"0 0 100 100\"><g stroke-dasharray=\"4 2\" stroke=\"#0000FF\"><line x1=\"10\" y1=\"20\" x2=\"90\" y2=\"20\"/></g><line x1=\"10\" y1=\"50\" x2=\"90\" y2=\"50\" stroke=\"rgba(255, 0, 0, 0.5)\"/></svg>";
        var sb = new StringBuilder();
        // Act
        PdfSvgVectorRenderer.RenderSvg(sb, 200, 0, 0, 100, 100, svg);
        // Assert
        string ops = sb.ToString();
        int dashOnIdx = ops.IndexOf("[ 4 2 ] 0 d", StringComparison.Ordinal);
        Assert.IsTrue(dashOnIdx >= 0);
        Assert.AreEqual(dashOnIdx, ops.LastIndexOf("[ 4 2 ] 0 d", StringComparison.Ordinal));
        Assert.IsTrue(ops.IndexOf("1 0 0 RG", StringComparison.Ordinal) > dashOnIdx);
    }

    /// <summary>測試 SVG 使用百分比通道 rgb(100%, 0%, 100%) 與 rgba(0%, 100%, 0%, 50%) 時，應正確換算為 0..255 全色域而非誤當整數截斷。</summary>
    [TestMethod]
    public void Given_SvgWithPercentageRgbAndRgbaChannels_When_RenderSvg_Then_ScalesPercentageChannelsToFullRgbRange()
    {
        // Arrange
        const string svg = "<svg viewBox=\"0 0 100 100\"><rect x=\"5\" y=\"5\" width=\"80\" height=\"40\" fill=\"rgb(100%, 0%, 100%)\" stroke=\"rgba(0%, 100%, 0%, 50%)\"/></svg>";
        var sb = new StringBuilder();
        // Act
        PdfSvgVectorRenderer.RenderSvg(sb, 200, 0, 0, 100, 100, svg);
        // Assert
        string ops = sb.ToString();
        StringAssert.Contains(ops, "1 0 1 rg", StringComparison.Ordinal);
        StringAssert.Contains(ops, "0 1 0 RG", StringComparison.Ordinal);
    }

    /// <summary>測試 Composable 富文字行內元素（Element）掛載 Hyperlink 時，頁面應產生對應之可點擊 /Subtype /Link URI 註解。</summary>
    [TestMethod]
    public void Given_ComposedRichTextInlineElementWithHyperlink_When_BuiltToBytes_Then_EmitsUriLinkAnnotation()
    {
        // Arrange
        const string targetUri = "https://morion.example/inline-badge";
        PdfDocumentBuilder builder = MorionDocument.CreatePdf().Compose(root =>
            root.Text(rt => { rt.Span("Click badge: "); rt.Element(48, 16, box => box.Padding(2).Text("OPEN")).Hyperlink(targetUri); }));
        // Act
        byte[] pdfBytes = builder.ToBytes();
        // Assert
        CollectionAssert.Contains(ExtractPageLinkUris(pdfBytes, 1), targetUri);
    }

    /// <summary>測試 HTML 內超連結 &lt;a href&gt; 包裹非 base64 之 data:image/svg+xml 行內圖片與 HTML5 具名實體時，應產生連結註解並解碼實體。</summary>
    [TestMethod]
    public void Given_HtmlWithAnchorWrappingUrlEncodedSvgImgAndNamedEntities_When_ConvertHtmlToPdf_Then_EmitsLinkAndDecodedText()
    {
        // Arrange
        const string targetUri = "https://morion.example/svg-link";
        const string html =
            "<p>Caf&eacute; &alpha; &rarr; <a href=\"https://morion.example/svg-link\"><img src=\"data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 12'%3E%3Crect width='24' height='12' fill='%232563EB'/%3E%3C/svg%3E\" width=\"24pt\" height=\"12pt\"/></a></p>";
        // Act
        byte[] pdfBytes = MorionDocument.ConvertHtmlToPdf(html);
        // Assert
        string text = MorionDocument.ExtractPdfText(pdfBytes);
        StringAssert.Contains(text, "Caf\u00E9", StringComparison.Ordinal);
        StringAssert.Contains(text, "\u03B1", StringComparison.Ordinal);
        StringAssert.Contains(text, "\u2192", StringComparison.Ordinal);
        CollectionAssert.Contains(ExtractPageLinkUris(pdfBytes, 1), targetUri);
    }

    /// <summary>測試 CSS 引號內分號、Color 4 空白斜線透明色彩與 hsl()、3 值 border-radius、Flexbox 直接文字節點以及表格 caption/colgroup 皆能正確編譯。</summary>
    [TestMethod]
    public void Given_HtmlWithQuotedCssSemicolonsColor4FlexDirectTextAndColgroup_When_ConvertHtmlToPdf_Then_RendersAllContentCleanly()
    {
        // Arrange
        const string html =
            "<div style='font-family: \"Custom;Font\", sans-serif; color: hsl(215, 75%, 25%); background: rgb(240 249 255 / 85%); border: 1pt solid #1E40AFCC; border-radius: 4pt 8pt 12pt; padding: 6pt;'>Styled Header Block</div>" +
            "<div style=\"display: flex; gap: 8pt;\">DirectFlexLead<div style=\"flex: 1 1 90pt;\">ExpandedFlexBody</div></div>" +
            "<table><caption>Annual KPI Summary</caption><colgroup><col style=\"width: 110pt;\"/><col style=\"width: 160pt;\"/></colgroup><tr><td>Metric</td><td>99.95%</td></tr></table>";
        // Act
        byte[] pdfBytes = MorionDocument.ConvertHtmlToPdf(html);
        // Assert
        string text = MorionDocument.ExtractPdfText(pdfBytes);
        StringAssert.Contains(text, "Styled Header Block", StringComparison.Ordinal);
        StringAssert.Contains(text, "DirectFlexLead", StringComparison.Ordinal);
        StringAssert.Contains(text, "ExpandedFlexBody", StringComparison.Ordinal);
        StringAssert.Contains(text, "Annual KPI Summary", StringComparison.Ordinal);
        StringAssert.Contains(text, "99.95%", StringComparison.Ordinal);
    }

    private static byte[] BuildSignedV2CrlWithExtension(X509Certificate2 issuer, string extOid, bool critical, byte[] extValueDer)
    {
        var tbs = new AsnWriter(AsnEncodingRules.DER);
        using (tbs.PushSequence())
        {
            tbs.WriteInteger(1);
            using (tbs.PushSequence()) { tbs.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidSha256WithRsa); tbs.WriteNull(); }
            tbs.WriteEncodedValue(issuer.SubjectName.RawData);
            tbs.WriteUtcTime(BaseNotBefore);
            tbs.WriteUtcTime(LongNotAfter);
            using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
            using (tbs.PushSequence()) using (tbs.PushSequence())
            {
                tbs.WriteObjectIdentifier(extOid);
                if (critical) tbs.WriteBoolean(true);
                tbs.WriteOctetString(extValueDer);
            }
        }
        byte[] tbsBytes = tbs.Encode();
        using RSA rsa = issuer.GetRSAPrivateKey()!;
        byte[] sig = rsa.SignData(tbsBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var crl = new AsnWriter(AsnEncodingRules.DER);
        using (crl.PushSequence())
        {
            crl.WriteEncodedValue(tbsBytes);
            using (crl.PushSequence()) { crl.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidSha256WithRsa); crl.WriteNull(); }
            crl.WriteBitString(sig);
        }
        return crl.Encode();
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);
    private static byte[] StreamObj(string dictEntries, byte[] data) =>
        PdfWriterEngine.BuildStreamObject(string.Create(CultureInfo.InvariantCulture, $"<< {dictEntries} /Length {data.Length} >>").Replace("<<  /Length", "<< /Length", StringComparison.Ordinal), data);

    private static byte[] AssembleClassicPdf(string version, List<byte[]> objects, string extraTrailer = "")
    {
        using var ms = new MemoryStream(2048);
        void W(string s) => ms.Write(Ascii(s));
        W($"%PDF-{version}\n");
        var offsets = new List<long>(objects.Count + 1) { 0 };
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            W(string.Create(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n"));
            ms.Write(objects[i]);
            W("\nendobj\n");
        }
        long xrefPos = ms.Position;
        W(string.Create(CultureInfo.InvariantCulture, $"xref\n0 {offsets.Count}\n0000000000 65535 f \n"));
        for (int i = 1; i < offsets.Count; i++) W(string.Create(CultureInfo.InvariantCulture, $"{offsets[i]:D10} 00000 n \n"));
        W(string.Create(CultureInfo.InvariantCulture, $"trailer\n<< /Size {offsets.Count} /Root 1 0 R {extraTrailer}>>\nstartxref\n{xrefPos}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static byte[] BuildMinimalType1Pdf(byte[] contentStream, byte[]? toUnicodeCmap, string? extraFontEntries)
    {
        string extra = string.IsNullOrWhiteSpace(extraFontEntries) ? string.Empty : " " + extraFontEntries.Trim();
        string tuRef = toUnicodeCmap is not null ? " /ToUnicode 6 0 R" : string.Empty;
        var objs = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"), Ascii("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>"),
            Ascii($"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica{tuRef}{extra} >>"), StreamObj(string.Empty, contentStream)
        };
        if (toUnicodeCmap is not null) objs.Add(StreamObj(string.Empty, toUnicodeCmap));
        return AssembleClassicPdf("1.4", objs);
    }

    private static byte[] BuildEncryptedPdfWithCustomStream(byte[] rawCustomStreamBytes, string filterAndParmsEntries, string password)
    {
        byte[] fileId = [0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80, 0x90, 0xA0, 0xB0, 0xC0, 0xD0, 0xE0, 0xF0, 0x01];
        PdfWriteEncryptor enc = PdfWriteEncryptor.Create(
            new PdfEncryptionOptions { UserPassword = password, OwnerPassword = password + "-owner", Algorithm = PdfEncryptionAlgorithm.Aes256 }, fileId);
        byte[] encryptedPageStreamObj = enc.EncryptUncompressedObjectBytes(5, StreamObj(string.Empty, Ascii("BT /F1 12 Tf 72 720 Td (Hello) Tj ET")));
        var objs = new List<byte[]>
        {
            Ascii("<< /Type /Catalog /Pages 2 0 R >>"), Ascii("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"), encryptedPageStreamObj,
            StreamObj(filterAndParmsEntries, rawCustomStreamBytes), enc.BuildEncryptDictionaryBytes()
        };
        string idHex = Convert.ToHexString(fileId);
        return AssembleClassicPdf("1.7", objs, $"/Encrypt 7 0 R /ID [ <{idHex}> <{idHex}> ] ");
    }

    private static byte[] BuildPdfWithInlineWidgetAnnotation()
    {
        const string w = "<< /Type /Annot /Subtype /Widget /FT /Tx /T (inlineNote) /V (Initial) /Rect [ 72 700 240 724 ] >>";
        return AssembleClassicPdf("1.4",
        [
            Ascii("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [ 5 0 R ] /DR << /Font << /F1 4 0 R >> >> /DA (/F1 10 Tf 0 g) >> >>"),
            Ascii("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            Ascii($"<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 6 0 R /Annots [ {w} 5 0 R ] >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"), Ascii(w), StreamObj(string.Empty, Ascii("BT /F1 12 Tf 72 750 Td ET"))
        ]);
    }

    private static byte[] BuildStaticXfaPdfWithNestedSubforms()
    {
        byte[] tpl = Encoding.UTF8.GetBytes("<template xmlns=\"http://www.xfa.org/schema/xfa-template/3.3/\"><subform name=\"form1\" layout=\"position\" x=\"10mm\" y=\"20mm\"><subform name=\"headerSection\" layout=\"position\" x=\"5mm\" y=\"10mm\"><field name=\"InvoiceNo\" x=\"5mm\" y=\"5mm\" w=\"45mm\" h=\"8mm\"><ui><textEdit/></ui></field></subform></subform></template>");
        byte[] ds = Encoding.UTF8.GetBytes("<xfa:datasets xmlns:xfa=\"http://www.xfa.org/schema/xfa-data/1.0/\"><xfa:data><form1><headerSection><InvoiceNo>INV-9001</InvoiceNo></headerSection></form1></xfa:data></xfa:datasets>");
        byte[] bg = Ascii("0.95 0.95 0.95 rg 36 36 540 720 re f\nBT /F1 12 Tf 50 750 Td (Static Background Template) Tj ET");
        return AssembleClassicPdf("1.7",
        [
            Ascii("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [ 7 0 R ] /XFA [ (template) 5 0 R (datasets) 6 0 R ] >> >>"),
            Ascii("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 595 842 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 8 0 R /Annots [ 7 0 R ] >>"),
            Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"), StreamObj(string.Empty, tpl), StreamObj(string.Empty, ds),
            Ascii("<< /Type /Annot /Subtype /Widget /FT /Tx /T (InvoiceNo) /Rect [ 56 720 184 744 ] >>"), StreamObj(string.Empty, bg)
        ]);
    }

    private static byte[]? ExtractFirstFontFile2Bytes(byte[] pdfBytes)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        foreach (int objId in doc.KnownObjectNumbers)
            if (doc.ResolveObject(objId) is PdfDict dict && dict.TryGet("FontFile2", out PdfObject? r) && doc.ResolveStream(r) is { } s)
                return doc.GetStreamBytes(s);
        return null;
    }

    private static int FindFirstLinkAnnotObjectId(byte[] pdfBytes)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfArray annots = doc.ResolveArray(doc.GetPage(1).PageDict.Entries["Annots"])!;
        for (int i = 0; i < annots.Count; i++)
            if (annots[i] is PdfIndirectRef r && doc.ResolveDict(r) is { } d && string.Equals(d.GetName("Subtype"), "Link", StringComparison.Ordinal))
                return r.ObjectNumber;
        throw new InvalidOperationException("No indirect /Link annotation found.");
    }

    private static byte[] AppendClassicIncrementalObjectReplacement(byte[] signedPdf, int objNumber, string newObjectBody)
    {
        int prevXref, size, rootObjId;
        using (PdfReaderDocument doc = PdfReaderDocument.Open(signedPdf))
        {
            prevXref = (int)doc.LastXrefOffset;
            size = Math.Max(doc.MaxObjectId + 1, objNumber + 1);
            rootObjId = doc.CatalogObjectNumber;
        }
        using var ms = new MemoryStream(signedPdf.Length + 512);
        ms.Write(signedPdf, 0, signedPdf.Length);
        if (signedPdf[^1] != (byte)'\n') ms.WriteByte((byte)'\n');
        long objOffset = ms.Position;
        ms.Write(Ascii(string.Create(CultureInfo.InvariantCulture, $"{objNumber} 0 obj\n{newObjectBody}\nendobj\n")));
        long xrefOffset = ms.Position;
        ms.Write(Ascii(string.Create(CultureInfo.InvariantCulture,
            $"xref\n0 1\n0000000000 65535 f \n{objNumber} 1\n{objOffset:D10} 00000 n \n" +
            $"trailer\n<< /Size {size} /Root {rootObjId} 0 R /Prev {prevXref} >>\nstartxref\n{xrefOffset}\n%%EOF\n")));
        return ms.ToArray();
    }

    private static byte[] BuildMismatchedHashCmsDer(byte[] content, X509Certificate2 signer)
    {
        var aw = new AsnWriter(AsnEncodingRules.DER);
        using (aw.PushSetOf())
        {
            using (aw.PushSequence()) { aw.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidContentType); using (aw.PushSetOf()) aw.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidIdData); }
            using (aw.PushSequence()) { aw.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidMessageDigest); using (aw.PushSetOf()) aw.WriteOctetString(SHA256.HashData(content)); }
        }
        byte[] derSet = aw.Encode();
        using RSA rsa = signer.GetRSAPrivateKey()!;
        byte[] sig = rsa.SignData(derSet, HashAlgorithmName.SHA384, RSASignaturePadding.Pkcs1);
        byte[] imp = (byte[])derSet.Clone();
        imp[0] = 0xA0;
        return EncodeCmsSignedData(PdfCmsSignedDataBuilder.OidIdData, null, signer, PdfCmsSignedDataBuilder.OidSha256, imp, PdfCmsSignedDataBuilder.OidSha384WithRsa, sig);
    }

    private static byte[] BuildTstCmsWithoutSignedAttrsDer(byte[] documentBytes, X509Certificate2 tsa)
    {
        var tst = new AsnWriter(AsnEncodingRules.DER);
        using (tst.PushSequence())
        {
            tst.WriteInteger(1); tst.WriteObjectIdentifier("1.2.3.4.1");
            using (tst.PushSequence()) { using (tst.PushSequence()) { tst.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidSha256); tst.WriteNull(); } tst.WriteOctetString(SHA256.HashData(documentBytes)); }
            tst.WriteInteger(1); tst.WriteGeneralizedTime(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), omitFractionalSeconds: true);
        }
        byte[] tstBytes = tst.Encode();
        using RSA rsa = tsa.GetRSAPrivateKey()!;
        byte[] sig = rsa.SignData(tstBytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return EncodeCmsSignedData(PdfCmsSignedDataBuilder.OidTstInfo, tstBytes, tsa, PdfCmsSignedDataBuilder.OidSha256, null, PdfCmsSignedDataBuilder.OidSha256WithRsa, sig);
    }

    private static byte[] EncodeCmsSignedData(
        string eContentTypeOid, byte[]? encapContent, X509Certificate2 signer, string digestAlgOid, byte[]? implicitSignedAttrs, string sigAlgOid, byte[] sigValue)
    {
        var w = new AsnWriter(AsnEncodingRules.DER);
        using (w.PushSequence())
        {
            w.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidIdSignedData);
            using (w.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
            using (w.PushSequence())
            {
                w.WriteInteger(1);
                using (w.PushSetOf()) using (w.PushSequence()) { w.WriteObjectIdentifier(digestAlgOid); w.WriteNull(); }
                using (w.PushSequence())
                {
                    w.WriteObjectIdentifier(eContentTypeOid);
                    if (encapContent is not null) using (w.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true))) w.WriteOctetString(encapContent);
                }
                using (w.PushSetOf(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true))) w.WriteEncodedValue(signer.RawData);
                using (w.PushSetOf()) using (w.PushSequence())
                {
                    w.WriteInteger(1);
                    using (w.PushSequence()) { w.WriteEncodedValue(signer.IssuerName.RawData); w.WriteInteger(new BigInteger(signer.SerialNumberBytes.ToArray(), true, true)); }
                    using (w.PushSequence()) { w.WriteObjectIdentifier(digestAlgOid); w.WriteNull(); }
                    if (implicitSignedAttrs is not null) w.WriteEncodedValue(implicitSignedAttrs);
                    using (w.PushSequence()) { w.WriteObjectIdentifier(sigAlgOid); w.WriteNull(); }
                    w.WriteOctetString(sigValue);
                }
            }
        }
        return w.Encode();
    }

    private static string ExtractCatalogXmpXml(byte[] pdfBytes)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        return Encoding.UTF8.GetString(doc.GetStreamBytes(doc.ResolveStream(doc.Catalog!.Entries["Metadata"])!));
    }

    private static List<double> ExtractFirstStitchingFunctionBounds(byte[] pdfBytes)
    {
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        foreach (int objId in doc.KnownObjectNumbers)
        {
            if (doc.ResolveObject(objId) is not PdfDict dict) continue;
            PdfDict? fn = dict.GetInt("FunctionType") == 3 ? dict : (dict.TryGet("Function", out PdfObject? r) ? doc.ResolveDict(r) : null);
            if (fn is null || fn.GetInt("FunctionType") != 3 || fn.GetArray("Bounds") is not { } b) continue;
            var result = new List<double>(b.Count);
            for (int i = 0; i < b.Count; i++) if (doc.Resolve(b[i]) is PdfNumber num) result.Add(num.Value);
            return result;
        }
        return [];
    }

    private static List<string> ExtractPageLinkUris(byte[] pdfBytes, int page1Based)
    {
        var uris = new List<string>();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        if (!doc.GetPage(page1Based).PageDict.TryGet("Annots", out PdfObject? raw) || doc.ResolveArray(raw) is not { } annots) return uris;
        for (int i = 0; i < annots.Count; i++)
            if (doc.ResolveDict(annots[i]) is { } a && string.Equals(a.GetName("Subtype"), "Link", StringComparison.Ordinal) &&
                a.TryGet("A", out PdfObject? ra) && doc.ResolveDict(ra) is { } act && act.GetString("URI") is { } uri)
                uris.Add(uri);
        return uris;
    }

    private static PdfSignatureVerificationOptions CreateChainVerifyOptions(X509Certificate2 root, DateTime verifyUtc) => new()
    {
        ValidateCertificateChain = true, RevocationMode = X509RevocationMode.NoCheck, VerificationTimeUtc = verifyUtc, TrustedRootCertificates = [root]
    };

    private static X509Certificate2 CreateRootCa(string subjectName, DateTimeOffset notBefore, DateTimeOffset notAfter)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        return req.CreateSelfSigned(notBefore, notAfter);
    }

    private static X509Certificate2 CreateLeafCert(string subjectName, X509Certificate2 issuer, DateTimeOffset notBefore, DateTimeOffset notAfter, bool isTsa = false)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(isTsa ? X509KeyUsageFlags.DigitalSignature : X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, true));
        if (isTsa) req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.8")], critical: true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        byte[] serial = [isTsa ? (byte)0x71 : (byte)0x41, 0x52, 0x63, (byte)(subjectName.Length + 1)];
        using X509Certificate2 pub = req.Create(issuer, notBefore, notAfter, serial);
        return pub.CopyWithPrivateKey(rsa);
    }
}
