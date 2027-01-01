using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Formats.Asn1;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Signatures;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 蝚砌?頛?Core ??PDF 瘛勗漲蝔賣銋?函蝞勗?葫閰佗?撽? FlateBomb ?脰風?redictor ?蔣?楨銵??湔皞Ｖ???/// 敺芰 XRef/NameTree ?脰風???楨銵??脤?銴飛?? Dispose 瑼Ｘ?rueType Format 12?AdES VRI ?格?萸?/// ??signedAttrs 銋?RFC 5652 CMS 撽偷?Map beginbfrange 皞Ｖ??銵?? NaN/Infinity ?脰風??/// </summary>
[TestClass]
public sealed class PdfCoreInternalSemanticsTests
{
    /// <summary>
    /// 撽???Flate 銝脫?閫??蝮株???128 MiB 摰銝???<see cref="PdfStreamFilters.DecodeFlate"/> 銝???銝?靘?嚗蝡? <see cref="InvalidDataException"/>??    /// </summary>
    [TestMethod]
    public void Given_FlateBombExceeding128MiB_When_DecodeFlateCalled_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] compressedBomb;
        using (var ms = new MemoryStream())
        {
            using (var zlib = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            {
                byte[] zeroChunk = new byte[1024 * 1024];
                for (int i = 0; i < 129; i++)
                    zlib.Write(zeroChunk, 0, zeroChunk.Length);
            }
            compressedBomb = ms.ToArray();
        }

        // Act
        Action act = () => PdfStreamFilters.DecodeFlate(compressedBomb);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>
    /// 撽? PNG Predictor ?喳????32 雿?銋?皞Ｖ?銋?憭?Columns ??銝??潛?皞Ｖ??揣撘???憭?    /// </summary>
    [TestMethod]
    public void Given_PngPredictorWithOverflowingColumns_When_ApplyPredictorIfNeeded_Then_ReturnsSafelyWithoutCrash()
    {
        // Arrange
        byte[] payload = [0, 1, 2, 3, 4, 5, 6, 7];
        var decodeParms = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Predictor"] = new PdfNumber(12),
            ["Columns"] = new PdfNumber(600_000_000),
            ["Colors"] = new PdfNumber(4),
            ["BitsPerComponent"] = new PdfNumber(8)
        });

        // Act
        byte[] output = PdfStreamFilters.ApplyPredictorIfNeeded(payload, decodeParms);

        // Assert
        CollectionAssert.AreEqual(payload, output);
    }

    /// <summary>
    /// 撽? TIFF Predictor 2 ?喳????32 雿?銋?皞Ｖ?銋?憭?Columns ??銝??潛?皞Ｖ???憭?    /// </summary>
    [TestMethod]
    public void Given_TiffPredictor2WithOverflowingColumns_When_ApplyPredictorIfNeeded_Then_ReturnsSafelyWithoutCrash()
    {
        // Arrange
        byte[] payload = [1, 2, 3, 4, 5, 6, 7, 8];
        var decodeParms = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Predictor"] = new PdfNumber(2),
            ["Columns"] = new PdfNumber(600_000_000),
            ["Colors"] = new PdfNumber(4),
            ["BitsPerComponent"] = new PdfNumber(8)
        });

        // Act
        byte[] output = PdfStreamFilters.ApplyPredictorIfNeeded(payload, decodeParms);

        // Assert
        CollectionAssert.AreEqual(payload, output);
    }

    /// <summary>
    /// 撽??? <see cref="StringBuilder"/> ??銴飛? <see cref="PdfStreamBuilderPool"/> ???駁?嚗????詨?撖虫????蝯血???怎垢??    /// </summary>
    [TestMethod]
    public void Given_SameStringBuilderReturnedTwice_When_RentingTwice_Then_ReturnsDistinctInstances()
    {
        // Arrange
        StringBuilder target = new(4096);
        PdfStreamBuilderPool.Return(target);
        PdfStreamBuilderPool.Return(target);

        // Act
        StringBuilder first = PdfStreamBuilderPool.Rent(128);
        StringBuilder second = PdfStreamBuilderPool.Rent(128);
        bool sameRef = ReferenceEquals(first, second);
        PdfStreamBuilderPool.Return(first);
        PdfStreamBuilderPool.Return(second);

        // Assert
        Assert.IsFalse(sameRef, "Double-returned StringBuilder must never be rented out twice simultaneously.");
    }

    /// <summary>
    /// 撽?撌脤??曆? <see cref="PooledPdfByteStream"/> ?典???<see cref="PooledPdfByteStream.WrittenSpan"/> ??? <see cref="ObjectDisposedException"/>??    /// </summary>
    [TestMethod]
    public void Given_DisposedPooledPdfByteStream_When_AccessingWrittenSpan_Then_ThrowsObjectDisposedException()
    {
        // Arrange
        var stream = new PooledPdfByteStream(256);
        stream.WriteByte(0x41);
        stream.Dispose();

        // Act
        Action act = () => _ = stream.WrittenSpan.Length;

        // Assert
        Assert.ThrowsException<ObjectDisposedException>(act);
    }

    /// <summary>
    /// 撽??詨耦 TrueType 摮???cmap Format 12 ??<c>nGroups</c> 頞? <see cref="int.MaxValue"/> ??<see cref="TrueTypeFontParser.TryParse"/> ???典???<see langword="false"/> ??? <see cref="OverflowException"/>??    /// </summary>
    [TestMethod]
    public void Given_MalformedTrueTypeWithOverflowingFormat12Groups_When_TryParseCalled_Then_ReturnsFalseWithoutOverflow()
    {
        // Arrange
        byte[] syntheticTtf = BuildMinimalSyntheticTtfWithHugeCmapFormat12();

        // Act
        bool parsed = TrueTypeFontParser.TryParse(syntheticTtf, faceIndex: 0, out ParsedTrueTypeFont? font);

        // Assert
        Assert.IsFalse(parsed);
        Assert.IsNull(font);
    }

    /// <summary>
    /// 撽?敶勗?撖祇?銋?????32 雿??湔皞Ｖ???<see cref="PureManagedImageCodec.EncodePngOrManagedFallback"/> ?迤蝣箸???<see cref="ArgumentException"/>??    /// </summary>
    [TestMethod]
    public void Given_ImageDimensionsOverflowingInt32Stride_When_EncodePngOrManagedFallbackCalled_Then_ThrowsArgumentException()
    {
        // Arrange
        var malformed = new DecodedRgbaImage(600_000_000, 4, new byte[16], HasNonOpaqueAlpha: false);

        // Act
        Action act = () => PureManagedImageCodec.EncodePngOrManagedFallback(malformed);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 撽???XRef ?拐辣銝脫??敶Ｘ?敺芰??10??1??0嚗?嚗?see cref="PdfXrefParser.GetObjectByteOffset"/> ??瘛勗漲銝?? <see langword="null"/> ???潛???皞Ｖ???    /// </summary>
    [TestMethod]
    public void Given_CyclicXrefObjectStreamEntries_When_GetObjectByteOffsetCalled_Then_ReturnsNullWithoutStackOverflow()
    {
        // Arrange
        byte[] cyclicXrefPdf = BuildMinimalPdfWithCyclicXrefObjStm();
        var parser = new PdfXrefParser(cyclicXrefPdf);

        // Act
        long? offset = parser.GetObjectByteOffset(10);

        // Assert
        Assert.IsNull(offset);
    }

    /// <summary>
    /// 撽???PDF ??<c>/EmbeddedFiles /Kids</c> ?迂璅孵耦??儐?唳?嚗?閬里?貉??辣?賢??摰蝯迫???潛???皞Ｖ???    /// </summary>
    [TestMethod]
    public void Given_CyclicEmbeddedFilesNameTree_When_AuditingAndExtractingAttachments_Then_TerminatesWithoutStackOverflow()
    {
        // Arrange
        byte[] cyclicNameTreePdf = BuildMinimalPdfWithCyclicEmbeddedFilesTree();

        // Act
        PdfConformanceAuditReport report = PdfConformanceAuditor.Audit(cyclicNameTreePdf, PdfConformanceProfile.PdfA2b);
        IReadOnlyList<PdfFileAttachment> attachments = PdfOverlayOperations.ReadAttachments(cyclicNameTreePdf);

        // Assert
        Assert.IsNotNull(report);
        Assert.AreEqual(0, attachments.Count);
    }

    /// <summary>
    /// 撽???PAdES LTV <c>/DSS /VRI</c> 靘?ISO 32000-2 雿輻?格??<c>/Cert</c>??c>/OCSP</c>??c>/CRL</c> ??<see cref="PdfLtvSignatureWriter.GetDssMaxObjectByteOffset"/> ?賣迤蝣箇??亙?憭找????宏??    /// </summary>
    [TestMethod]
    public void Given_PdfWithDssSingularVriKeys_When_GetDssMaxObjectByteOffsetCalled_Then_IncludesSingularVriObjectOffset()
    {
        // Arrange
        byte[] dssPdf = BuildMinimalPdfWithSingularVriKeys(out long expectedMaxOffset);

        // Act
        long? actualMaxOffset = PdfLtvSignatureWriter.GetDssMaxObjectByteOffset(dssPdf, readOptions: null);

        // Assert
        Assert.IsTrue(actualMaxOffset.HasValue);
        Assert.AreEqual(expectedMaxOffset, actualMaxOffset.Value);
    }

    /// <summary>
    /// 撽?蝚血? RFC 5652 禮5.3 銝???<c>signedAttrs</c> ???Ｗ? CMS 蝪賜?嚗撽?甇?Ⅱ?辣雿?蝯??賢???????蝣澆飛撽???    /// </summary>
    [TestMethod]
    public void Given_Rfc5652DetachedCmsWithoutSignedAttrs_When_VerifyCmsCalled_Then_ReportsValidDigestAndCrypto()
    {
        // Arrange
        byte[] docBytes = Encoding.UTF8.GetBytes("RFC 5652 direct detached signature payload.");
        using RSA rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Morion Direct CMS Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        byte[] cmsDer = BuildDetachedCmsWithoutSignedAttrs(docBytes, rsa, cert);
        var opts = new PdfSignatureVerificationOptions { ValidateCertificateChain = false };

        // Act
        PdfCmsVerificationOutcome outcome = PdfCmsSignedDataVerifier.VerifyCms(cmsDer, docBytes, isDocumentTimestamp: false, opts);

        // Assert
        Assert.IsTrue(outcome.IsValidCms, string.Join("; ", outcome.Diagnostics));
        Assert.IsTrue(outcome.IsDigestValid, string.Join("; ", outcome.Diagnostics));
        Assert.IsTrue(outcome.IsCryptographicallyValid, string.Join("; ", outcome.Diagnostics));
    }

    /// <summary>
    /// 撽?? <c>signedAttrs</c> ???Ｗ? CMS 蝪賜??潭?隞嗡????剔??寞?嚗?閬?撖Ⅳ摮賊?霅????勗仃??    /// </summary>
    [TestMethod]
    public void Given_TamperedBytesForCmsWithoutSignedAttrs_When_VerifyCmsCalled_Then_ReportsInvalidDigestAndCrypto()
    {
        // Arrange
        byte[] docBytes = Encoding.UTF8.GetBytes("Original signed content.");
        byte[] tamperedBytes = Encoding.UTF8.GetBytes("Tampered signed content!");
        using RSA rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Morion Direct CMS Tamper", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        byte[] cmsDer = BuildDetachedCmsWithoutSignedAttrs(docBytes, rsa, cert);
        var opts = new PdfSignatureVerificationOptions { ValidateCertificateChain = false };

        // Act
        PdfCmsVerificationOutcome outcome = PdfCmsSignedDataVerifier.VerifyCms(cmsDer, tamperedBytes, isDocumentTimestamp: false, opts);

        // Assert
        Assert.IsTrue(outcome.IsValidCms);
        Assert.IsFalse(outcome.IsDigestValid);
        Assert.IsFalse(outcome.IsCryptographicallyValid);
    }

    /// <summary>
    /// 撽? ToUnicode CMap ??<c>beginbfrange</c> ?擃??身摰? 4 雿?蝯誨蝣潸??????嚗??????湔皞Ｖ??撣詻?    /// </summary>
    [TestMethod]
    public void Given_CMapBeginBfRangeWithHighBitFourByteCodes_When_DecodingFont_Then_DoesNotOverflow()
    {
        // Arrange
        const string cmapText = """
            /CIDInit /ProcSet findresource begin
            12 dict begin
            begincmap
            1 begincodespacerange
            <00000000> <FFFFFFFF>
            endcodespacerange
            2 beginbfrange
            <80000000> <80000001> <0041>
            <80000005> <80000001> <0042>
            endbfrange
            endcmap
            """;
        var fontDict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Type"] = new PdfName("Font"),
            ["Subtype"] = new PdfName("Type0"),
            ["Encoding"] = new PdfName("Identity-H"),
            ["ToUnicode"] = new PdfStream(PdfDict.Empty, Encoding.ASCII.GetBytes(cmapText))
        });

        // Act
        PdfFontDecoder decoder = PdfFontDecoder.FromFontDict(fontDict, static o => o, static s => s.RawData);
        (string decoded, _) = decoder.DecodeString([0x80, 0x00, 0x00, 0x00]);

        // Assert
        Assert.IsNotNull(decoder);
        Assert.AreEqual("A", decoded);
    }

    /// <summary>
    /// 撽???<see cref="PdfLayoutRichTextRenderer.TryDrawSingleLine"/> ?嗅 <see cref="double.NaN"/> ??<see cref="double.PositiveInfinity"/> 撖砍漲??銝?頛詨???漣璅潦?    /// </summary>
    [TestMethod]
    public void Given_NaNAndInfinityBoxWidth_When_TryDrawSingleLineCalled_Then_EmitsOnlyFiniteCoordinates()
    {
        // Arrange
        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(
            PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        var rich = new PdfRichTextBuilder();
        rich.Span("A");
        var sb = new StringBuilder();

        // Act
        bool nanOk = PdfLayoutRichTextRenderer.TryDrawSingleLine(
            sb, 842.0, 36.0, double.NaN, 50.0, rich, TextAlignment.Center,
            registry, tokenReplacer: null, parentIsRtl: false, cascadedDefault: null, out _);
        bool infOk = PdfLayoutRichTextRenderer.TryDrawSingleLine(
            sb, 842.0, 36.0, double.PositiveInfinity, 80.0, rich, TextAlignment.Right,
            registry, tokenReplacer: null, parentIsRtl: false, cascadedDefault: null, out _);
        string ops = sb.ToString();

        // Assert
        Assert.IsTrue(nanOk);
        Assert.IsTrue(infOk);
        Assert.IsFalse(ops.Contains("NaN", StringComparison.OrdinalIgnoreCase), $"Found NaN in stream: {ops}");
        Assert.IsFalse(ops.Contains("Infinity", StringComparison.OrdinalIgnoreCase), $"Found Infinity in stream: {ops}");
    }

    private static byte[] BuildMinimalSyntheticTtfWithHugeCmapFormat12()
    {
        // Minimal table directory with head, hhea, maxp, hmtx, cmap (Format 12 with nGroups = 0xFFFFFFFF)
        (string Tag, byte[] Data)[] tables =
        [
            ("cmap", BuildHugeFormat12Cmap()),
            ("head", BuildMinimalHead()),
            ("hhea", BuildMinimalHhea()),
            ("hmtx", new byte[8]),
            ("maxp", BuildMinimalMaxp())
        ];

        int dirEnd = 12 + tables.Length * 16;
        using var ms = new MemoryStream();
        Span<byte> hdr = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(hdr[..4], 0x00010000u);
        BinaryPrimitives.WriteUInt16BigEndian(hdr.Slice(4, 2), (ushort)tables.Length);
        ms.Write(hdr);

        int offset = dirEnd;
        Span<byte> rec = stackalloc byte[16];
        foreach ((string tag, byte[] data) in tables)
        {
            Encoding.ASCII.GetBytes(tag, rec[..4]);
            BinaryPrimitives.WriteUInt32BigEndian(rec.Slice(4, 4), 0);
            BinaryPrimitives.WriteUInt32BigEndian(rec.Slice(8, 4), (uint)offset);
            BinaryPrimitives.WriteUInt32BigEndian(rec.Slice(12, 4), (uint)data.Length);
            ms.Write(rec);
            offset += (data.Length + 3) & ~3;
        }

        foreach ((_, byte[] data) in tables)
        {
            ms.Write(data);
            int pad = ((data.Length + 3) & ~3) - data.Length;
            for (int p = 0; p < pad; p++) ms.WriteByte(0);
        }

        return ms.ToArray();
    }

    private static byte[] BuildHugeFormat12Cmap()
    {
        byte[] cmap = new byte[12 + 28];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2, 2), 1); // numTables = 1
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4, 2), 3); // platformID = 3
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6, 2), 10); // encodingID = 10
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8, 4), 12); // subtable offset = 12
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(12, 2), 12); // format = 12
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(16, 4), 28); // length = 28
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(24, 4), 0xFFFFFFFFu); // nGroups overflows signed int
        return cmap;
    }

    private static byte[] BuildMinimalHead()
    {
        byte[] head = new byte[54];
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18, 2), 1000); // unitsPerEm
        return head;
    }

    private static byte[] BuildMinimalHhea()
    {
        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6, 2), -200);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34, 2), 2); // numberOfHMetrics
        return hhea;
    }

    private static byte[] BuildMinimalMaxp()
    {
        byte[] maxp = new byte[6];
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4, 2), 2); // numGlyphs
        return maxp;
    }

    private static byte[] BuildMinimalPdfWithCyclicXrefObjStm()
    {
        using var ms = new MemoryStream();
        WriteAscii(ms, "%PDF-1.7\n");
        long xrefPos = ms.Position;
        // 2 entries at Index [10 2]: obj 10 -> type 2 (compressed) in objStm 11, obj 11 -> type 2 in objStm 10
        byte[] rawEntries =
        [
            2, 0, 0, 0, 11, 0, 0,
            2, 0, 0, 0, 10, 0, 0
        ];
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture,
            $"12 0 obj\n<< /Type /XRef /Size 13 /W [ 1 4 2 ] /Index [ 10 2 ] /Root 1 0 R /Length {rawEntries.Length} >>\nstream\n"));
        ms.Write(rawEntries);
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"\nendstream\nendobj\nstartxref\n{xrefPos}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static byte[] BuildMinimalPdfWithCyclicEmbeddedFilesTree()
    {
        var objects = new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R /Names << /EmbeddedFiles 4 0 R >> >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] >>"),
            [4] = Encoding.ASCII.GetBytes("<< /Kids [ 4 0 R ] >>")
        };
        return BuildClassicXrefPdf(objects, rootId: 1, out _);
    }

    private static byte[] BuildMinimalPdfWithSingularVriKeys(out long maxVriOffset)
    {
        var objects = new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R /DSS 4 0 R >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] >>"),
            [4] = Encoding.ASCII.GetBytes("<< /VRI << /AABBCC << /Cert [ 10 0 R ] /OCSP [ 11 0 R ] /CRL [ 12 0 R ] >> >> >>"),
            [10] = Encoding.ASCII.GetBytes("<< /Length 0 >>\nstream\n\nendstream"),
            [11] = Encoding.ASCII.GetBytes("<< /Length 0 >>\nstream\n\nendstream"),
            [12] = Encoding.ASCII.GetBytes("<< /Length 0 >>\nstream\n\nendstream")
        };
        byte[] pdf = BuildClassicXrefPdf(objects, rootId: 1, out Dictionary<int, long> offsets);
        maxVriOffset = offsets[12];
        return pdf;
    }

    private static byte[] BuildClassicXrefPdf(SortedDictionary<int, byte[]> objects, int rootId, out Dictionary<int, long> offsets)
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
            $"trailer\n<< /Size {maxId + 1} /Root {rootId} 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static byte[] BuildDetachedCmsWithoutSignedAttrs(byte[] content, RSA rsa, X509Certificate2 cert)
    {
        byte[] signature = rsa.SignData(content, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        byte[] certDer = cert.RawData;
        byte[] issuerDer = cert.IssuerName.RawData;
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
                    writer.WriteInteger(1); // CMSVersion = 1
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
                    }
                    using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
                    {
                        writer.WriteEncodedValue(certDer);
                    }
                    using (writer.PushSetOf())
                    {
                        using (writer.PushSequence())
                        {
                            writer.WriteInteger(1);
                            using (writer.PushSequence())
                            {
                                writer.WriteEncodedValue(issuerDer);
                                writer.WriteInteger(new System.Numerics.BigInteger(serialBigEndian, isUnsigned: true, isBigEndian: true));
                            }
                            using (writer.PushSequence())
                            {
                                writer.WriteObjectIdentifier(PdfCmsSignedDataBuilder.OidSha256);
                                writer.WriteNull();
                            }
                            // Omit signedAttrs per RFC 5652 禮5.3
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

    private static void WriteAscii(Stream s, string text) => s.Write(Encoding.ASCII.GetBytes(text));
}
