using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PdfSecurityAndTrueTypeTests
{
    private static readonly byte[] FixedFileId =
    [
        0x01, 0x23, 0x45, 0x67, 0x89, 0xAB, 0xCD, 0xEF,
        0xFE, 0xDC, 0xBA, 0x98, 0x76, 0x54, 0x32, 0x10
    ];

    /// <summary>
    /// 測試純託管 RC4 串流加密對標準已知向量 (RFC 6229) 之輸出與對稱往返正確性。
    /// </summary>
    [TestMethod]
    public void Given_KnownRc4Vector_When_Transformed_Then_MatchesExpectedCiphertextAndRoundTrips()
    {
        // Arrange
        byte[] key = Encoding.ASCII.GetBytes("Key");
        byte[] plain = Encoding.ASCII.GetBytes("Plaintext");
        byte[] expected = [0xBB, 0xF3, 0x16, 0xE8, 0xD9, 0x40, 0xAF, 0x0A, 0xD3];

        // Act
        byte[] cipher = PdfRc4Cipher.Transform(key, plain);
        byte[] decrypted = PdfRc4Cipher.Transform(key, cipher);

        // Assert
        CollectionAssert.AreEqual(expected, cipher);
        CollectionAssert.AreEqual(plain, decrypted);
    }

    /// <summary>
    /// 測試 PDF V=1/R=2 (RC4-40) 與 V=2/R=3 (RC4-128) 使用者密碼、擁有者密碼驗證與錯誤密碼拒絕行為。
    /// </summary>
    [TestMethod]
    [DataRow(1, 2, 40)]
    [DataRow(2, 3, 128)]
    public void Given_Rc4EncryptedPdfParams_When_AuthenticatingAndDecrypting_Then_UserAndOwnerRoundTrip(int version, int revision, int keyBits)
    {
        // Arrange
        PdfEncryptParams encParams = PdfSecurityHandler.CreateTestEncryptParams(
            version, revision, keyBits, "user-pass", "owner-pass", -4, FixedFileId, true, "V2", "V2", out _);
        PdfSecurityHandler encryptor = PdfSecurityHandler.Create(encParams, "user-pass");
        byte[] plainStream = Encoding.UTF8.GetBytes("BT /F1 12 Tf (Hello RC4 PDF) Tj ET");
        byte[] plainString = Encoding.UTF8.GetBytes("Confidential Title");

        byte[] encStream = encryptor.EncryptStream(plainStream, objectNumber: 7, generationNumber: 0);
        byte[] encString = encryptor.EncryptString(plainString, objectNumber: 3, generationNumber: 0);

        // Act
        PdfSecurityHandler userHandler = PdfSecurityHandler.Create(encParams, "user-pass");
        PdfSecurityHandler ownerHandler = PdfSecurityHandler.Create(encParams, "owner-pass");
        byte[] decStreamUser = userHandler.DecryptStream(encStream, 7, 0);
        byte[] decStringOwner = ownerHandler.DecryptString(encString, 3, 0);

        // Assert
        Assert.IsFalse(userHandler.AuthenticatedAsOwner);
        Assert.IsTrue(ownerHandler.AuthenticatedAsOwner);
        CollectionAssert.AreNotEqual(plainStream, encStream);
        CollectionAssert.AreEqual(plainStream, decStreamUser);
        CollectionAssert.AreEqual(plainString, decStringOwner);
        Assert.ThrowsException<PdfEncryptionException>(() => PdfSecurityHandler.Create(encParams, "wrong-password"));
    }

    /// <summary>
    /// 測試空使用者密碼於呼叫端傳入 null 時能跨 R=3/R=4/R=6 自動嘗試空密碼通過認證。
    /// </summary>
    [TestMethod]
    [DataRow(2, 3, 128, "V2")]
    [DataRow(4, 4, 128, "AESV2")]
    [DataRow(5, 6, 256, "AESV3")]
    public void Given_EmptyUserPassword_When_CallerPassesNull_Then_AutoAuthenticatesAndDecrypts(int version, int revision, int keyBits, string method)
    {
        // Arrange
        PdfEncryptParams encParams = PdfSecurityHandler.CreateTestEncryptParams(
            version, revision, keyBits, string.Empty, "owner-only-secret", -4, FixedFileId, true, method, method, out _);
        PdfSecurityHandler encryptor = PdfSecurityHandler.Create(encParams, "owner-only-secret");
        byte[] payload = Encoding.UTF8.GetBytes("Auto-open encrypted payload 繁體中文");
        byte[] cipher = encryptor.EncryptStream(payload, 12, 0);

        // Act
        PdfSecurityHandler reader = PdfSecurityHandler.Create(encParams, password: null);
        byte[] plain = reader.DecryptStream(cipher, 12, 0);

        // Assert
        Assert.IsFalse(reader.AuthenticatedAsOwner);
        CollectionAssert.AreEqual(payload, plain);
    }

    /// <summary>
    /// 測試 PDF V=4/R=4 (AES-128-CBC /AESV2) 搭配 /EncryptMetadata false 時，金鑰推導含 0xFFFFFFFF 且 Metadata 串流不解密。
    /// </summary>
    [TestMethod]
    public void Given_Aes128V4R4WithUnencryptedMetadata_When_Decrypting_Then_MetadataPassthroughAndContentDecrypted()
    {
        // Arrange
        PdfEncryptParams encParams = PdfSecurityHandler.CreateTestEncryptParams(
            4, 4, 128, "aes128-user", "aes128-owner", -3904, FixedFileId, encryptMetadata: false, "AESV2", "AESV2", out _);
        PdfSecurityHandler handler = PdfSecurityHandler.Create(encParams, "aes128-user");
        byte[] contentPlain = Encoding.UTF8.GetBytes("AES-128-CBC stream content payload with PKCS7 padding check!");
        byte[] metadataPlain = Encoding.UTF8.GetBytes("<x:xmpmeta>Plaintext XMP</x:xmpmeta>");

        byte[] contentCipher = handler.EncryptStream(contentPlain, 15, 0, isMetadataStream: false);
        byte[] metadataStored = handler.EncryptStream(metadataPlain, 16, 0, isMetadataStream: true);

        // Act
        PdfSecurityHandler ownerHandler = PdfSecurityHandler.Create(encParams, "aes128-owner");
        byte[] decryptedContent = ownerHandler.DecryptStream(contentCipher, 15, 0, isMetadataStream: false);
        byte[] decryptedMetadata = ownerHandler.DecryptStream(metadataStored, 16, 0, isMetadataStream: true);

        // Assert
        Assert.IsFalse(ownerHandler.EncryptMetadata);
        Assert.IsTrue(ownerHandler.AuthenticatedAsOwner);
        CollectionAssert.AreEqual(metadataPlain, metadataStored);
        CollectionAssert.AreEqual(metadataPlain, decryptedMetadata);
        CollectionAssert.AreEqual(contentPlain, decryptedContent);
    }

    /// <summary>
    /// 測試 PDF V=5/R=5 與 ISO 32000-2 V=5/R=6 (AES-256-CBC /AESV3 + Algorithm 2.B 迭代雜湊) 支援 UTF-8 密碼與 User/Owner 雙驗證。
    /// </summary>
    [TestMethod]
    [DataRow(5)]
    [DataRow(6)]
    public void Given_Aes256V5R5OrR6WithUtf8Passwords_When_Decrypting_Then_UserAndOwnerAuthSucceedAndWrongPasswordFails(int revision)
    {
        // Arrange
        const string userPwd = "使用者密碼-2026";
        const string ownerPwd = "擁有者密碼-Admin";
        PdfEncryptParams encParams = PdfSecurityHandler.CreateTestEncryptParams(
            5, revision, 256, userPwd, ownerPwd, -4, FixedFileId, true, "AESV3", "AESV3", out byte[] expectedFileKey);

        PdfSecurityHandler encHandler = PdfSecurityHandler.Create(encParams, userPwd);
        byte[] plainStream = Encoding.UTF8.GetBytes("ISO 32000-2 PDF 2.0 AES-256-CBC stream body 測試文字");
        byte[] plainString = Encoding.UTF8.GetBytes("Encrypted Title String");
        byte[] encStream = encHandler.EncryptStream(plainStream, 4, 0);
        byte[] encString = encHandler.EncryptString(plainString, 5, 0);

        // Act
        PdfSecurityHandler userReader = PdfSecurityHandler.Create(encParams, userPwd);
        PdfSecurityHandler ownerReader = PdfSecurityHandler.Create(encParams, ownerPwd);
        byte[] decStream = ownerReader.DecryptStream(encStream, 4, 0);
        byte[] decString = userReader.DecryptString(encString, 5, 0);

        // Assert
        Assert.AreEqual(32, expectedFileKey.Length);
        Assert.IsFalse(userReader.AuthenticatedAsOwner);
        Assert.IsTrue(ownerReader.AuthenticatedAsOwner);
        CollectionAssert.AreEqual(plainStream, decStream);
        CollectionAssert.AreEqual(plainString, decString);
        Assert.ThrowsException<PdfEncryptionException>(() => PdfSecurityHandler.Create(encParams, "錯誤密碼"));
    }

    /// <summary>
    /// 測試 /Identity (None) Crypt Filter 維持明文穿透不破壞原始資料。
    /// </summary>
    [TestMethod]
    public void Given_IdentityCryptFilter_When_Decrypting_Then_ReturnsUnmodifiedPlaintext()
    {
        // Arrange
        PdfEncryptParams encParams = PdfSecurityHandler.CreateTestEncryptParams(
            4, 4, 128, string.Empty, "owner", -4, FixedFileId, true, "Identity", "None", out _);
        PdfSecurityHandler handler = PdfSecurityHandler.Create(encParams, null);
        byte[] raw = [0x10, 0x20, 0x30, 0x40, 0x50];

        // Act
        byte[] streamOut = handler.DecryptStream(raw, 2, 0);
        byte[] stringOut = handler.DecryptString(raw, 2, 0);

        // Assert
        CollectionAssert.AreEqual(raw, streamOut);
        CollectionAssert.AreEqual(raw, stringOut);
    }

    /// <summary>
    /// 測試合成 TrueType 字型於短/長 loca 與 cmap Format 4 / Format 12 (含非 BMP U+20000) 下之完整指標、字寬與字形索引解析。
    /// </summary>
    [TestMethod]
    [DataRow((short)0, false)]
    [DataRow((short)1, true)]
    public void Given_SyntheticTrueTypeFont_When_Parsed_Then_ExtractsMetricsCmapAndAdvanceWidths(short locaFormat, bool includeFormat12)
    {
        // Arrange
        byte[] ttfBytes = BuildSyntheticTrueTypeFont("MorionSynthetic", locaFormat, includeFormat12);

        // Act
        ParsedTrueTypeFont font = TrueTypeFontParser.Parse(ttfBytes);

        // Assert
        Assert.AreEqual((ushort)1000, font.UnitsPerEm);
        Assert.AreEqual(9, font.NumGlyphs);
        Assert.AreEqual("MorionSynthetic", font.PostScriptName);
        Assert.AreEqual(880, font.Ascent1000);
        Assert.AreEqual(-120, font.Descent1000);
        Assert.AreEqual(720, font.CapHeight1000);
        Assert.AreEqual(-10.5, font.ItalicAngle, 0.01);
        Assert.AreEqual((ushort)1, font.GetGlyphId('A'));
        Assert.AreEqual((ushort)5, font.GetGlyphId('中'));
        Assert.AreEqual((ushort)6, font.GetGlyphId('文'));
        Assert.AreEqual(600, font.GetCodePointWidth1000('A'));
        Assert.AreEqual(1000, font.GetCodePointWidth1000('中'));
        Assert.AreEqual((ushort)0, font.GetGlyphId(0x9999));

        if (includeFormat12)
        {
            Assert.AreEqual((ushort)7, font.GetGlyphId(0x20000));
            Assert.AreEqual(1000, font.GetCodePointWidth1000(0x20000));
        }
    }

    /// <summary>
    /// 測試 TrueType Collection (.ttc) 能依 faceIndex 精準挑選指定字型面並拒絕越界索引。
    /// </summary>
    [TestMethod]
    public void Given_SyntheticTtcCollection_When_ParsedByFaceIndex_Then_SelectsRequestedFace()
    {
        // Arrange
        byte[] face0 = BuildSyntheticTrueTypeFont("MorionFaceZero", locaFormat: 1, includeFormat12: false);
        byte[] face1 = BuildSyntheticTrueTypeFont("MorionFaceOne", locaFormat: 0, includeFormat12: true);
        byte[] ttc = BuildSyntheticTtc(face0, face1);

        // Act
        ParsedTrueTypeFont parsed0 = TrueTypeFontParser.Parse(ttc, faceIndex: 0);
        ParsedTrueTypeFont parsed1 = TrueTypeFontParser.Parse(ttc, faceIndex: 1);

        // Assert
        Assert.AreEqual("MorionFaceZero", parsed0.PostScriptName);
        Assert.AreEqual("MorionFaceOne", parsed1.PostScriptName);
        Assert.AreEqual((ushort)7, parsed1.GetGlyphId(0x20000));
        Assert.ThrowsException<InvalidDataException>(() => TrueTypeFontParser.Parse(ttc, faceIndex: 2));
    }

    /// <summary>
    /// 測試 TrueType 子集化器遞迴收集複合字形組件、壓縮 GID、重寫複合字形組件索引，並產出通過校驗和與重新解析之最小 TTF。
    /// </summary>
    [TestMethod]
    public void Given_SyntheticFontWithCompositeGlyph_When_Subsetted_Then_ResolvesClosureRewritesIdsAndValidatesChecksums()
    {
        // Arrange
        byte[] fullTtf = BuildSyntheticTrueTypeFont("MorionComposite", locaFormat: 1, includeFormat12: true);
        ParsedTrueTypeFont parsed = TrueTypeFontParser.Parse(fullTtf);

        // Act: request only 'A' (oldGid=1) and '中' (oldGid=5, composite referencing oldGid=3 and oldGid=4)
        TrueTypeSubsetResult subset = TrueTypeFontSubsetter.CreateSubset(parsed, ['A', '中']);
        ParsedTrueTypeFont reparsed = TrueTypeFontParser.Parse(subset.FontBytes);

        // Assert: .notdef(0), 'A'(1), '中'(5), compA(3), compB(4) => exactly 5 glyphs
        Assert.AreEqual(5, reparsed.NumGlyphs);
        Assert.AreEqual(subset.CodePointToNewGid['A'], reparsed.GetGlyphId('A'));
        Assert.AreEqual(subset.CodePointToNewGid['中'], reparsed.GetGlyphId('中'));
        Assert.AreEqual((ushort)0, reparsed.GetGlyphId('B'));
        Assert.AreEqual((ushort)0, reparsed.GetGlyphId('Z'));

        // Verify composite glyph component GIDs were rewritten to the compact subset GIDs
        ushort compositeNewGid = subset.CodePointToNewGid['中'];
        ushort expectedComp1 = subset.OldGidToNewGid[3];
        ushort expectedComp2 = subset.OldGidToNewGid[4];
        ReadOnlySpan<byte> subGlyf = reparsed.GetTableSpan("glyf");
        int gStart = reparsed.LocaOffsets[compositeNewGid];
        int gLen = reparsed.LocaOffsets[compositeNewGid + 1] - gStart;
        ReadOnlySpan<byte> compGlyph = subGlyf.Slice(gStart, gLen);

        Assert.IsTrue(BinaryPrimitives.ReadInt16BigEndian(compGlyph.Slice(0, 2)) < 0);
        ushort rewrittenComp1 = BinaryPrimitives.ReadUInt16BigEndian(compGlyph.Slice(12, 2));
        // Component 1 has flags (MORE_COMPONENTS | ARG_1_AND_2_ARE_WORDS | WE_HAVE_A_SCALE) => 4 header + 4 args + 2 scale = 10 bytes
        ushort rewrittenComp2 = BinaryPrimitives.ReadUInt16BigEndian(compGlyph.Slice(22, 2));
        Assert.AreEqual(expectedComp1, rewrittenComp1);
        Assert.AreEqual(expectedComp2, rewrittenComp2);

        // Verify SFNT whole-font checksum == 0xB1B0AFBA and every table checksum matches
        Assert.AreEqual(0xB1B0AFBAu, TrueTypeFontSubsetter.ComputeTableChecksum(subset.FontBytes));
        foreach (KeyValuePair<string, TrueTypeTableRecord> kvp in reparsed.Tables)
        {
            byte[] tblBytes = reparsed.GetTableSpan(kvp.Key).ToArray();
            if (kvp.Key == "head") BinaryPrimitives.WriteUInt32BigEndian(tblBytes.AsSpan(8, 4), 0u);
            Assert.AreEqual(kvp.Value.CheckSum, TrueTypeFontSubsetter.ComputeTableChecksum(tblBytes), $"Table '{kvp.Key}' checksum mismatch.");
        }
    }

    /// <summary>
    /// 測試 PdfEmbeddedFontManager 追蹤字元、輸出 /Identity-H 16-bit BE 子集 GID Hex、精確量測字寬、
    /// 產生 /W、/ToUnicode CMap (含非 BMP 代理對) 與可解壓驗證之 /FontFile2。
    /// </summary>
    [TestMethod]
    public void Given_EmbeddedFontManagerWithSyntheticTtf_When_EncodingAndBuilding_Then_ProducesDeterministicCidFont2Artifacts()
    {
        // Arrange
        byte[] ttfBytes = BuildSyntheticTrueTypeFont("MorionPdfFont", locaFormat: 1, includeFormat12: true);
        PdfEmbeddedFontManager manager1 = PdfEmbeddedFontManager.Create(ttfBytes, autoDiscoverSystemFont: false);
        PdfEmbeddedFontManager manager2 = PdfEmbeddedFontManager.Create(ttfBytes, autoDiscoverSystemFont: false);
        string sample = "A中\U00020000A";

        // Act
        string hex1 = manager1.EncodeToSubsetGidHex(sample);
        string hex2 = manager2.EncodeToSubsetGidHex(sample);
        double widthPt = manager1.MeasureTextWidthPt("A中", 12.0);
        PdfEmbeddedFontArtifacts artifacts1 = manager1.BuildEmbeddedFontArtifacts();
        PdfEmbeddedFontArtifacts artifacts2 = manager2.BuildEmbeddedFontArtifacts();

        // Assert
        Assert.IsTrue(manager1.HasEmbeddedFont);
        Assert.IsTrue(manager1.HasUsedGlyphs);
        Assert.IsTrue(manager1.CanEncode("A中"));
        Assert.AreEqual("0001000200030001", hex1);
        Assert.AreEqual(hex1, hex2);
        Assert.AreEqual(19.2, widthPt, 0.01); // (600 + 1000) * 12 / 1000 = 19.2pt
        Assert.AreEqual(artifacts1.SubsetFontName, artifacts2.SubsetFontName);
        StringAssert.EndsWith(artifacts1.SubsetFontName, "+MorionPdfFont", StringComparison.Ordinal);
        StringAssert.Contains(artifacts1.WidthsArray, "[ 0 [ 500 600 1000 1000", StringComparison.Ordinal);

        string toUnicode = Encoding.ASCII.GetString(artifacts1.ToUnicodeCMapBytes);
        StringAssert.Contains(toUnicode, "begincmap", StringComparison.Ordinal);
        StringAssert.Contains(toUnicode, "<0001> <0041>", StringComparison.Ordinal);
        StringAssert.Contains(toUnicode, "<0002> <4E2D>", StringComparison.Ordinal);
        StringAssert.Contains(toUnicode, "<0003> <D840DC00>", StringComparison.Ordinal);
        StringAssert.Contains(toUnicode, "endcmap", StringComparison.Ordinal);

        // Verify PDF dictionary helpers & ZLib /FontFile2 decompression round-trip
        StringAssert.Contains(artifacts1.BuildType0FontDict(10, 11), "/Encoding /Identity-H", StringComparison.Ordinal);
        StringAssert.Contains(artifacts1.BuildCidFontDict(12), "/Subtype /CIDFontType2", StringComparison.Ordinal);
        StringAssert.Contains(artifacts1.BuildFontDescriptorDict(13), "/FontFile2 13 0 R", StringComparison.Ordinal);
        StringAssert.Contains(artifacts1.BuildFontFile2StreamDict(), $"/Length1 {artifacts1.SubsetTtfBytes.Length}", StringComparison.Ordinal);

        using var ms = new MemoryStream(artifacts1.CompressedFontFile2Bytes);
        using var zlib = new ZLibStream(ms, CompressionMode.Decompress);
        using var decompressed = new MemoryStream();
        zlib.CopyTo(decompressed);
        CollectionAssert.AreEqual(artifacts1.SubsetTtfBytes, decompressed.ToArray());
        Assert.IsTrue(TrueTypeFontParser.Parse(decompressed.ToArray()).NumGlyphs >= 6);
    }

    /// <summary>
    /// 測試 /MSung-Light 回退用 BuildUniCnsToUnicodeCMap 涵蓋完整 16-bit 碼位區間且每段符合 CMap 100 筆上限規範。
    /// </summary>
    [TestMethod]
    public void Given_FallbackUniCnsCMap_When_Built_Then_CoversFullUtf16RangeInValidBlocks()
    {
        // Arrange
        // Act
        byte[] cmapBytes = PdfEmbeddedFontManager.BuildUniCnsToUnicodeCMap();
        string text = Encoding.ASCII.GetString(cmapBytes);

        // Assert
        StringAssert.Contains(text, "100 beginbfrange", StringComparison.Ordinal);
        StringAssert.Contains(text, "56 beginbfrange", StringComparison.Ordinal);
        StringAssert.Contains(text, "<0000> <00FF> <0000>", StringComparison.Ordinal);
        StringAssert.Contains(text, "<FF00> <FFFF> <FF00>", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試無效或空字型位元組能安全降級為無嵌入字型而不拋出例外。
    /// </summary>
    [TestMethod]
    public void Given_InvalidFontBytes_When_CreatingEmbeddedFontManager_Then_FallsBackGracefully()
    {
        // Arrange
        // Act
        PdfEmbeddedFontManager mgr = PdfEmbeddedFontManager.Create([0x00, 0x01, 0x02], autoDiscoverSystemFont: false);

        // Assert
        Assert.IsFalse(mgr.HasEmbeddedFont);
        Assert.IsFalse(mgr.CanEncode("Hello"));
        Assert.AreEqual(string.Empty, mgr.EncodeToSubsetGidHex("Hello"));
        Assert.IsTrue(mgr.MeasureTextWidthPt("Hello", 12.0) > 0.0);
        Assert.ThrowsException<InvalidOperationException>(() => mgr.BuildEmbeddedFontArtifacts());
    }

    private static void W16(byte[] b, int o, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(o, 2), v);
    private static void WS16(byte[] b, int o, short v) => BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(o, 2), v);
    private static void W32(byte[] b, int o, uint v) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(o, 4), v);

    private static byte[] BuildSyntheticTrueTypeFont(string postScriptName, short locaFormat, bool includeFormat12)
    {
        // 9 glyphs: 0=.notdef, 1='A', 2='B', 3=comp1, 4=comp2, 5='中'(composite 3+4), 6='文', 7=U+20000, 8='Z'
        ushort[] widths = [500, 600, 650, 400, 200, 1000, 1000, 1000, 700];
        short[] lsbs = [0, 20, 20, 10, 10, 0, 0, 0, 15];
        byte[][] glyphs =
        [
            BuildSimpleGlyph(0, 0, 400, 700), BuildSimpleGlyph(20, 0, 580, 720), BuildSimpleGlyph(20, 0, 620, 720),
            BuildSimpleGlyph(10, 0, 380, 700), BuildSimpleGlyph(10, 400, 190, 750), BuildCompositeGlyph(3, 4),
            BuildSimpleGlyph(0, 0, 950, 800), BuildSimpleGlyph(0, 0, 950, 800), BuildSimpleGlyph(15, 0, 680, 720)
        ];

        using var glyfMs = new MemoryStream();
        int[] offsets = new int[glyphs.Length + 1];
        for (int i = 0; i < glyphs.Length; i++)
        {
            offsets[i] = (int)glyfMs.Position;
            glyfMs.Write(glyphs[i]);
            for (int p = 0, pad = (4 - (glyphs[i].Length & 3)) & 3; p < pad; p++) glyfMs.WriteByte(0);
        }

        offsets[glyphs.Length] = (int)glyfMs.Position;
        byte[] loca = new byte[offsets.Length * (locaFormat == 0 ? 2 : 4)];
        for (int i = 0; i < offsets.Length; i++)
        {
            if (locaFormat == 0) W16(loca, i * 2, (ushort)(offsets[i] / 2));
            else W32(loca, i * 4, (uint)offsets[i]);
        }

        byte[] head = new byte[54];
        W32(head, 0, 0x00010000u); W32(head, 12, 0x5F0F3CF5u); W16(head, 18, 1000);
        WS16(head, 36, -100); WS16(head, 38, -200); WS16(head, 40, 1000); WS16(head, 42, 900); WS16(head, 50, locaFormat);

        byte[] hhea = new byte[36];
        W32(hhea, 0, 0x00010000u); WS16(hhea, 4, 880); WS16(hhea, 6, -120); W16(hhea, 34, (ushort)widths.Length);

        byte[] maxp = new byte[32];
        W32(maxp, 0, 0x00010000u); W16(maxp, 4, (ushort)widths.Length);

        byte[] hmtx = new byte[widths.Length * 4];
        for (int i = 0; i < widths.Length; i++) { W16(hmtx, i * 4, widths[i]); WS16(hmtx, i * 4 + 2, lsbs[i]); }

        byte[] os2 = new byte[96];
        W16(os2, 0, 2); W16(os2, 4, 500); WS16(os2, 68, 880); WS16(os2, 70, -120); WS16(os2, 88, 720);

        byte[] post = new byte[32];
        W32(post, 0, 0x00030000u); BinaryPrimitives.WriteInt32BigEndian(post.AsSpan(4, 4), (int)(-10.5 * 65536));

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["OS/2"] = os2, ["cmap"] = BuildTestCmapTable(includeFormat12), ["glyf"] = glyfMs.ToArray(),
            ["head"] = head, ["hhea"] = hhea, ["hmtx"] = hmtx, ["loca"] = loca, ["maxp"] = maxp,
            ["name"] = BuildNameTable(postScriptName), ["post"] = post
        };

        return AssembleSfnt(tables);
    }

    private static byte[] BuildSimpleGlyph(short xMin, short yMin, short xMax, short yMax)
    {
        byte[] g = new byte[16];
        WS16(g, 0, 1); WS16(g, 2, xMin); WS16(g, 4, yMin); WS16(g, 6, xMax); WS16(g, 8, yMax);
        return g;
    }

    private static byte[] BuildCompositeGlyph(ushort comp1Gid, ushort comp2Gid)
    {
        byte[] g = new byte[30];
        WS16(g, 0, -1); WS16(g, 6, 950); WS16(g, 8, 800);
        // Component 1: MORE_COMPONENTS | ARG_1_AND_2_ARE_WORDS | WE_HAVE_A_SCALE (0x0029)
        W16(g, 10, 0x0029); W16(g, 12, comp1Gid); WS16(g, 18, 0x4000);
        // Component 2: WE_HAVE_AN_X_AND_Y_SCALE (0x0040)
        W16(g, 20, 0x0040); W16(g, 22, comp2Gid); WS16(g, 26, 0x4000); WS16(g, 28, 0x4000);
        return g;
    }

    private static byte[] BuildNameTable(string psName)
    {
        byte[] utf16 = Encoding.BigEndianUnicode.GetBytes(psName);
        byte[] tbl = new byte[18 + utf16.Length];
        W16(tbl, 2, 1); W16(tbl, 4, 18); W16(tbl, 6, 3); W16(tbl, 8, 1); W16(tbl, 10, 0x0409); W16(tbl, 12, 6); W16(tbl, 14, (ushort)utf16.Length);
        utf16.CopyTo(tbl.AsSpan(18));
        return tbl;
    }

    private static byte[] BuildTestCmapTable(bool includeFormat12)
    {
        (ushort Start, ushort End, short Delta)[] segs =
        [
            (0x0041, 0x0042, unchecked((short)(1 - 0x0041))), (0x005A, 0x005A, unchecked((short)(8 - 0x005A))),
            (0x4E2D, 0x4E2D, unchecked((short)(5 - 0x4E2D))), (0x6587, 0x6587, unchecked((short)(6 - 0x6587))),
            (0xFFFF, 0xFFFF, 1)
        ];

        int segCountX2 = segs.Length * 2, endBase = 14, startBase = endBase + segCountX2 + 2, deltaBase = startBase + segCountX2;
        byte[] fmt4 = new byte[16 + segCountX2 * 4];
        W16(fmt4, 0, 4); W16(fmt4, 2, (ushort)fmt4.Length); W16(fmt4, 6, (ushort)segCountX2);
        for (int i = 0; i < segs.Length; i++)
        {
            W16(fmt4, endBase + i * 2, segs[i].End); W16(fmt4, startBase + i * 2, segs[i].Start); WS16(fmt4, deltaBase + i * 2, segs[i].Delta);
        }

        if (!includeFormat12)
        {
            byte[] cmap = new byte[12 + fmt4.Length];
            W16(cmap, 2, 1); W16(cmap, 4, 3); W16(cmap, 6, 1); W32(cmap, 8, 12u);
            fmt4.CopyTo(cmap.AsSpan(12));
            return cmap;
        }

        (int Start, int End, int Gid)[] groups = [(0x0041, 0x0042, 1), (0x005A, 0x005A, 8), (0x4E2D, 0x4E2D, 5), (0x6587, 0x6587, 6), (0x20000, 0x20000, 7)];
        byte[] fmt12 = new byte[16 + groups.Length * 12];
        W16(fmt12, 0, 12); W32(fmt12, 4, (uint)fmt12.Length); W32(fmt12, 12, (uint)groups.Length);
        for (int i = 0; i < groups.Length; i++)
        {
            int off = 16 + i * 12;
            W32(fmt12, off, (uint)groups[i].Start); W32(fmt12, off + 4, (uint)groups[i].End); W32(fmt12, off + 8, (uint)groups[i].Gid);
        }

        byte[] dual = new byte[20 + fmt4.Length + fmt12.Length];
        W16(dual, 2, 2); W16(dual, 4, 3); W16(dual, 6, 1); W32(dual, 8, 20u);
        W16(dual, 12, 3); W16(dual, 14, 10); W32(dual, 16, (uint)(20 + fmt4.Length));
        fmt4.CopyTo(dual.AsSpan(20)); fmt12.CopyTo(dual.AsSpan(20 + fmt4.Length));
        return dual;
    }

    private static byte[] AssembleSfnt(SortedDictionary<string, byte[]> tables)
    {
        int headerSize = 12 + tables.Count * 16, total = headerSize;
        foreach (byte[] t in tables.Values) total += (t.Length + 3) & ~3;

        byte[] sfnt = new byte[total];
        W32(sfnt, 0, 0x00010000u); W16(sfnt, 4, (ushort)tables.Count);
        int dirPos = 12, dataPos = headerSize, headOff = -1;
        foreach (KeyValuePair<string, byte[]> kvp in tables)
        {
            Encoding.ASCII.GetBytes(kvp.Key).AsSpan(0, 4).CopyTo(sfnt.AsSpan(dirPos, 4));
            W32(sfnt, dirPos + 4, TrueTypeFontSubsetter.ComputeTableChecksum(kvp.Value));
            W32(sfnt, dirPos + 8, (uint)dataPos); W32(sfnt, dirPos + 12, (uint)kvp.Value.Length);
            dirPos += 16;
            if (kvp.Key == "head") headOff = dataPos;
            kvp.Value.CopyTo(sfnt.AsSpan(dataPos));
            dataPos += (kvp.Value.Length + 3) & ~3;
        }

        if (headOff >= 0) W32(sfnt, headOff + 8, unchecked(0xB1B0AFBAu - TrueTypeFontSubsetter.ComputeTableChecksum(sfnt)));
        return sfnt;
    }

    private static byte[] BuildSyntheticTtc(byte[] face0, byte[] face1)
    {
        int face0Off = 20, face1Off = face0Off + face0.Length;
        byte[] ttc = new byte[face1Off + face1.Length];
        Encoding.ASCII.GetBytes("ttcf").CopyTo(ttc.AsSpan(0, 4));
        W32(ttc, 4, 0x00010000u); W32(ttc, 8, 2u); W32(ttc, 12, (uint)face0Off); W32(ttc, 16, (uint)face1Off);
        CopyAndRelocateSfnt(face0, ttc, face0Off);
        CopyAndRelocateSfnt(face1, ttc, face1Off);
        return ttc;
    }

    private static void CopyAndRelocateSfnt(byte[] sfnt, byte[] dest, int destOffset)
    {
        sfnt.CopyTo(dest.AsSpan(destOffset));
        ushort numTables = BinaryPrimitives.ReadUInt16BigEndian(dest.AsSpan(destOffset + 4, 2));
        for (int i = 0; i < numTables; i++)
        {
            int offField = destOffset + 12 + i * 16 + 8;
            W32(dest, offField, BinaryPrimitives.ReadUInt32BigEndian(dest.AsSpan(offField, 4)) + (uint)destOffset);
        }
    }
}
