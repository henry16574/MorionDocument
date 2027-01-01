using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PdfReaderAndParserTests
{
    /// <summary>
    /// 測試純託管 PDF 2.0 讀取器解析壓縮交叉參照串流 (/Type /XRef + PNG Up Predictor) 與壓縮物件串流 (/Type /ObjStm)。
    /// </summary>
    [TestMethod]
    public void Given_Pdf20WithXrefStreamAndObjectStream_When_Opened_Then_ResolvesCompressedObjectsAndText()
    {
        // Arrange
        byte[] pdfBytes = BuildDeterministicPdf20WithObjStmAndXrefStream("PDF 2.0 ObjStm Hello");

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfInspectionReport report = PdfPackageInspector.Inspect(pdfBytes);

        // Assert
        Assert.AreEqual("2.0", doc.PdfVersion);
        Assert.IsTrue(doc.UsesXrefStream);
        Assert.IsTrue(doc.HasValidXref);
        Assert.IsTrue(doc.HasEofMarker);
        Assert.AreEqual(1, doc.PageCount);
        Assert.IsTrue(doc.ExtractAllText().Contains("PDF 2.0 ObjStm Hello", StringComparison.Ordinal));
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual("2.0", report.PdfVersion);
        Assert.AreEqual(1, report.PageCount);
    }

    /// <summary>
    /// 測試 PDF 增量更新 (/Prev 鏈) 時，最新修訂區段覆寫舊版物件內容。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithIncrementalUpdate_When_Opened_Then_LatestRevisionOverridesPrevObject()
    {
        // Arrange
        byte[] pdfBytes = BuildDeterministicIncrementalUpdatePdf("Original Revision Text", "Updated Revision Text");

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        string text = doc.ExtractAllText();

        // Assert
        Assert.AreEqual(1, doc.PageCount);
        Assert.IsTrue(doc.HasValidXref);
        Assert.IsTrue(text.Contains("Updated Revision Text", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("Original Revision Text", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試全部 6 種 PDF 串流過濾器 (ASCIIHex, ASCII85, RunLength, LZW EarlyChange 0/1, Flate + PNG/TIFF Predictors) 與串接陣列解碼。
    /// </summary>
    [TestMethod]
    public void Given_AllPdfStreamFiltersAndPredictors_When_Decoded_Then_MatchesExactPlaintext()
    {
        // Arrange
        byte[] asciiHex = Encoding.ASCII.GetBytes("4D 6F 72 69 6F 6E 31>");
        byte[] ascii85 = Encoding.ASCII.GetBytes("z9jqo^~>"); // 4 zero bytes + "Man " (Wait: 9jqo^ = "Man ")
        byte[] runLength = [2, (byte)'A', (byte)'B', (byte)'C', 253, (byte)'Z', 128]; // "ABC" + 4*'Z'
        byte[] lzwEarly1 = EncodeLzwDeterministic("ABABABAB", earlyChange: 1);
        byte[] lzwEarly0 = EncodeLzwDeterministic("MORIONMORION", earlyChange: 0);

        // PNG Up predictor (filter=2) on 2 rows of 3 bytes: row0=[10,20,30], row1=[15,25,40] -> encoded row1=[5,5,10]
        byte[] pngUpRaw = CompressZlib([2, 10, 20, 30, 2, 5, 5, 10]);
        var pngParms = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Predictor"] = new PdfNumber(12, true),
            ["Colors"] = new PdfNumber(1, true),
            ["BitsPerComponent"] = new PdfNumber(8, true),
            ["Columns"] = new PdfNumber(3, true)
        });

        // TIFF Predictor 2 (8-bit RGB): pixel0=[10,20,30], pixel1=[12,25,36] -> diffs=[2,5,6]
        byte[] tiffRaw = CompressZlib([10, 20, 30, 2, 5, 6]);
        var tiffParms = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Predictor"] = new PdfNumber(2, true),
            ["Colors"] = new PdfNumber(3, true),
            ["BitsPerComponent"] = new PdfNumber(8, true),
            ["Columns"] = new PdfNumber(2, true)
        });

        // Chained [ /ASCIIHexDecode /FlateDecode ]
        byte[] chainedInput = Encoding.ASCII.GetBytes(Convert.ToHexString(CompressZlib(Encoding.ASCII.GetBytes("CHAIN-OK"))) + ">");
        var chainedDict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
        {
            ["Filter"] = new PdfArray([new PdfName("ASCIIHexDecode"), new PdfName("FlateDecode")])
        });

        // Act
        string decHex = Encoding.ASCII.GetString(PdfStreamFilters.DecodeAsciiHex(asciiHex));
        byte[] decA85 = PdfStreamFilters.DecodeAscii85(ascii85);
        string decRl = Encoding.ASCII.GetString(PdfStreamFilters.DecodeRunLength(runLength));
        string decLzw1 = Encoding.ASCII.GetString(PdfStreamFilters.DecodeLzw(lzwEarly1, new PdfDict(new Dictionary<string, PdfObject> { ["EarlyChange"] = new PdfNumber(1, true) })));
        string decLzw0 = Encoding.ASCII.GetString(PdfStreamFilters.DecodeLzw(lzwEarly0, new PdfDict(new Dictionary<string, PdfObject> { ["EarlyChange"] = new PdfNumber(0, true) })));
        byte[] decPngPred = PdfStreamFilters.ApplySingleFilter(pngUpRaw, "FlateDecode", pngParms);
        byte[] decTiffPred = PdfStreamFilters.ApplySingleFilter(tiffRaw, "FlateDecode", tiffParms);
        string decChained = Encoding.ASCII.GetString(PdfStreamFilters.Decode(chainedInput, chainedDict, static x => x));

        // Assert
        Assert.AreEqual("Morion1", decHex);
        CollectionAssert.AreEqual(new byte[] { 0, 0, 0, 0, (byte)'M', (byte)'a', (byte)'n', (byte)' ' }, decA85);
        Assert.AreEqual("ABCZZZZ", decRl);
        Assert.AreEqual("ABABABAB", decLzw1);
        Assert.AreEqual("MORIONMORION", decLzw0);
        CollectionAssert.AreEqual(new byte[] { 10, 20, 30, 15, 25, 40 }, decPngPred);
        CollectionAssert.AreEqual(new byte[] { 10, 20, 30, 12, 25, 36 }, decTiffPred);
        Assert.AreEqual("CHAIN-OK", decChained);
    }

    /// <summary>
    /// 測試 /ToUnicode CMap (bfchar、連續 bfrange 與陣列 bfrange) 與 WinAnsi /Differences 字型還原繁中與符號文字。
    /// </summary>
    [TestMethod]
    public void Given_ToUnicodeCMapAndDifferencesFont_When_Extracted_Then_DecodesCjkAndSymbolsAccurately()
    {
        // Arrange
        byte[] pdfBytes = BuildDeterministicCMapPdf();

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        string text = doc.GetPage(1).ExtractText();

        // Assert
        Assert.IsTrue(text.Contains("中文", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("ABC", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("測試", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("\u20AC100", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試詞彙座標邊界框 (GetWords)、Form XObject 遞迴與內嵌透明圖片 (Flate+SMask) 及 JPEG (DCTDecode) 萃取。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithPositionedWordsFormXObjectAndImages_When_Read_Then_ExtractsExactBoxesAndPngAlpha()
    {
        // Arrange
        byte[] pdfBytes = BuildDeterministicWordsAndImagesPdf();

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfReaderPage page = doc.GetPage(1);
        IReadOnlyList<PdfExtractedWord> words = page.GetWords();
        IReadOnlyList<PdfExtractedImage> images = page.GetImages();

        // Assert
        Assert.AreEqual(595.0, page.WidthPt, 0.5);
        Assert.AreEqual(842.0, page.HeightPt, 0.5);
        PdfExtractedWord? hello = FindWord(words, "Hello");
        PdfExtractedWord? formWord = FindWord(words, "InsideForm");
        Assert.IsNotNull(hello);
        Assert.IsNotNull(formWord);
        Assert.AreEqual(72.0, hello!.BoundingBox.Left, 2.0);
        Assert.AreEqual(700.0, hello.BoundingBox.Bottom, 2.0);

        Assert.AreEqual(2, images.Count);
        PdfExtractedImage flateImg = images[0];
        Assert.AreEqual(4, flateImg.WidthPx);
        Assert.AreEqual(4, flateImg.HeightPx);
        Assert.AreEqual(50.0, flateImg.BoundingBox.Left, 0.5);
        Assert.AreEqual(120.0, flateImg.BoundingBox.Width, 0.5);
        Assert.IsTrue(flateImg.TryGetPngBytes(out byte[] pngBytes));
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(pngBytes, out DecodedRgbaImage? decodedPng));
        Assert.IsTrue(decodedPng!.HasNonOpaqueAlpha);
        Assert.AreEqual((byte)128, decodedPng.RgbaPixels[3]);

        PdfExtractedImage jpegImg = images[1];
        Assert.AreEqual("DCTDecode", jpegImg.Filter);
        Assert.IsFalse(jpegImg.TryGetPngBytes(out _));
        Assert.IsTrue(jpegImg.RawBytes.Length >= 2 && jpegImg.RawBytes[0] == 0xFF && jpegImg.RawBytes[1] == 0xD8);
    }

    /// <summary>
    /// 測試加密 PDF（RC4-128 R=3、AES-128 R=4、AES-256 R=6）以正確使用者或擁有者密碼開啟時，應成功解密內容與中繼資料（正面測試）。
    /// </summary>
    [TestMethod]
    [DataRow(2, 3, 128, "V2", "V2", true)]
    [DataRow(4, 4, 128, "AESV2", "AESV2", false)]
    [DataRow(5, 6, 256, "AESV3", "AESV3", true)]
    public void Given_EncryptedPdf_When_OpenedWithCorrectPassword_Then_DecryptsContentAndMetadata(
        int version, int revision, int keyBits, string stmMethod, string strMethod, bool encryptMetadata)
    {
        // Arrange
        byte[] encPdf = BuildDeterministicEncryptedPdf(
            version, revision, keyBits, stmMethod, strMethod, encryptMetadata,
            userPwd: "user-pass", ownerPwd: "owner-pass",
            pageText: "Secret Payload 2026", title: "Confidential Doc");

        // Act
        using PdfReaderDocument docUser = PdfReaderDocument.Open(encPdf, new PdfReadOptions("user-pass"));
        using PdfReaderDocument docOwner = PdfReaderDocument.Open(encPdf, new PdfReadOptions("owner-pass"));
        PdfInspectionReport lockedReport = PdfPackageInspector.Inspect(encPdf);

        // Assert
        Assert.IsTrue(docUser.IsEncrypted);
        Assert.AreEqual(1, docUser.PageCount);
        Assert.IsTrue(docUser.ExtractAllText().Contains("Secret Payload 2026", StringComparison.Ordinal));
        Assert.AreEqual("Confidential Doc", docUser.Metadata.Title);
        Assert.IsTrue(docOwner.ExtractAllText().Contains("Secret Payload 2026", StringComparison.Ordinal));
        Assert.IsFalse(lockedReport.IsValid);
    }

    /// <summary>
    /// 測試加密 PDF（RC4-128 R=3、AES-128 R=4、AES-256 R=6）以錯誤密碼開啟時，應擲出 PdfEncryptionException（反面測試）。
    /// </summary>
    [TestMethod]
    [DataRow(2, 3, 128, "V2", "V2", true)]
    [DataRow(4, 4, 128, "AESV2", "AESV2", false)]
    [DataRow(5, 6, 256, "AESV3", "AESV3", true)]
    public void Given_EncryptedPdf_When_OpenedWithWrongPassword_Then_ThrowsPdfEncryptionException(
        int version, int revision, int keyBits, string stmMethod, string strMethod, bool encryptMetadata)
    {
        // Arrange
        byte[] encPdf = BuildDeterministicEncryptedPdf(
            version, revision, keyBits, stmMethod, strMethod, encryptMetadata,
            userPwd: "user-pass", ownerPwd: "owner-pass",
            pageText: "Secret Payload 2026", title: "Confidential Doc");

        // Act & Assert
        Assert.ThrowsException<PdfEncryptionException>(() => PdfReaderDocument.Open(encPdf, new PdfReadOptions("wrong-pass")));
    }

    /// <summary>
    /// 測試無 xref 標頭之精簡合成 PDF 仍可透過備援物件掃描萃取內文。
    /// </summary>
    [TestMethod]
    public void Given_MinimalSyntheticPdfWithoutXref_When_Opened_Then_ExtractsFallbackStreamText()
    {
        // Arrange
        byte[] minimalPdf = """
            %PDF-1.4
            1 0 obj
            << /Length 49 >>
            stream
            BT
            /F1 12 Tf
            (Weather Report for Hsinchu) Tj
            ET
            endstream
            endobj
            %%EOF
            """u8.ToArray();

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(minimalPdf);

        // Assert
        Assert.AreEqual("1.4", doc.PdfVersion);
        Assert.AreEqual(1, doc.PageCount);
        Assert.IsTrue(doc.ExtractAllText().Contains("Weather Report for Hsinchu", StringComparison.Ordinal));
    }

    private static PdfExtractedWord? FindWord(IReadOnlyList<PdfExtractedWord> words, string token)
    {
        foreach (PdfExtractedWord w in words)
            if (string.Equals(w.Text, token, StringComparison.Ordinal)) return w;
        return null;
    }

    private static byte[] CompressZlib(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true)) z.Write(raw, 0, raw.Length);
        return ms.ToArray();
    }

    private static byte[] BuildDeterministicPdf20WithObjStmAndXrefStream(string text)
    {
        using var ms = new MemoryStream();
        WriteAscii(ms, "%PDF-2.0\n%\xE2\xE3\xCF\xD3\n");

        // Object 4: Page content stream (uncompressed object)
        long off4 = ms.Position;
        byte[] contentZlib = CompressZlib(Encoding.ASCII.GetBytes($"BT /F1 12 Tf 1 0 0 1 72 720 Tm ({text}) Tj ET\n"));
        WriteStreamObj(ms, 4, $"<< /Filter /FlateDecode /Length {contentZlib.Length} >>", contentZlib);

        // Object 5: Object Stream (/Type /ObjStm) containing objects 1 (Catalog), 2 (Pages), 3 (Page)
        string body1 = "<< /Type /Catalog /Pages 2 0 R >>";
        string body2 = "<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>";
        string body3 = "<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >> /Contents 4 0 R >>";
        int offB1 = 0;
        int offB2 = body1.Length + 1;
        int offB3 = offB2 + body2.Length + 1;
        string header = string.Create(CultureInfo.InvariantCulture, $"1 {offB1} 2 {offB2} 3 {offB3}\n");
        byte[] objStmPlain = Encoding.ASCII.GetBytes(header + body1 + "\n" + body2 + "\n" + body3);
        byte[] objStmZlib = CompressZlib(objStmPlain);
        long off5 = ms.Position;
        WriteStreamObj(ms, 5, string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /ObjStm /N 3 /First {header.Length} /Filter /FlateDecode /Length {objStmZlib.Length} >>"), objStmZlib);

        // Object 6: Cross-Reference Stream (/Type /XRef) with /W [1 2 1] and PNG Up Predictor (12)
        long off6 = ms.Position;
        byte[][] rows =
        [
            [0, 0, 0, 255],                              // 0: free
            [2, 0, 5, 0],                                // 1: in ObjStm 5 idx 0
            [2, 0, 5, 1],                                // 2: in ObjStm 5 idx 1
            [2, 0, 5, 2],                                // 3: in ObjStm 5 idx 2
            [1, (byte)(off4 >> 8), (byte)off4, 0],       // 4: uncompressed
            [1, (byte)(off5 >> 8), (byte)off5, 0],       // 5: ObjStm
            [1, (byte)(off6 >> 8), (byte)off6, 0]        // 6: XRef stream itself
        ];
        byte[] predicted = ApplyPngUpPredictor(rows);
        byte[] xrefZlib = CompressZlib(predicted);
        WriteStreamObj(ms, 6, string.Create(CultureInfo.InvariantCulture,
            $"<< /Type /XRef /Size 7 /W [ 1 2 1 ] /Root 1 0 R /Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns 4 >> /Length {xrefZlib.Length} >>"), xrefZlib);

        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"startxref\n{off6}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static byte[] ApplyPngUpPredictor(byte[][] rows)
    {
        int cols = rows[0].Length;
        byte[] outBuf = new byte[rows.Length * (cols + 1)];
        byte[] prev = new byte[cols];
        for (int r = 0; r < rows.Length; r++)
        {
            int dst = r * (cols + 1);
            outBuf[dst] = 2; // PNG Up
            for (int c = 0; c < cols; c++)
                outBuf[dst + 1 + c] = (byte)(rows[r][c] - prev[c]);
            Buffer.BlockCopy(rows[r], 0, prev, 0, cols);
        }
        return outBuf;
    }

    private static byte[] BuildDeterministicIncrementalUpdatePdf(string originalText, string updatedText)
    {
        using var ms = new MemoryStream();
        WriteAscii(ms, "%PDF-1.7\n");
        var offs = new long[5];
        offs[1] = ms.Position; WriteAscii(ms, "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
        offs[2] = ms.Position; WriteAscii(ms, "2 0 obj\n<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>\nendobj\n");
        offs[3] = ms.Position; WriteAscii(ms, "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >> >> >> /Contents 4 0 R >>\nendobj\n");
        byte[] s1 = Encoding.ASCII.GetBytes($"BT /F1 12 Tf 72 700 Td ({originalText}) Tj ET\n");
        offs[4] = ms.Position; WriteStreamObj(ms, 4, $"<< /Length {s1.Length} >>", s1);

        long xref1 = ms.Position;
        WriteAscii(ms, "xref\n0 5\n0000000000 65535 f \n");
        for (int i = 1; i <= 4; i++) WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{offs[i]:D10} 00000 n \n"));
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"trailer\n<< /Size 5 /Root 1 0 R >>\nstartxref\n{xref1}\n%%EOF\n"));

        // Incremental update overriding object 4
        byte[] s2 = Encoding.ASCII.GetBytes($"BT /F1 12 Tf 72 700 Td ({updatedText}) Tj ET\n");
        long newOff4 = ms.Position;
        WriteStreamObj(ms, 4, $"<< /Length {s2.Length} >>", s2);
        long xref2 = ms.Position;
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture,
            $"xref\n4 1\n{newOff4:D10} 00000 n \ntrailer\n<< /Size 5 /Root 1 0 R /Prev {xref1} >>\nstartxref\n{xref2}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static byte[] BuildDeterministicCMapPdf()
    {
        const string cmap = """
            /CIDInit /ProcSet findresource begin
            12 dict begin
            begincmap
            1 begincodespacerange
            <0000> <FFFF>
            endcodespacerange
            2 beginbfchar
            <0001> <4E2D>
            <0002> <6587>
            endbfchar
            2 beginbfrange
            <0010> <0012> <0041>
            <0020> <0021> [<6E2C> <8A66>]
            endbfrange
            endcmap
            end
            end
            """;

        byte[] cmapBytes = Encoding.ASCII.GetBytes(cmap);
        byte[] content = Encoding.Latin1.GetBytes("BT /F0 14 Tf 1 0 0 1 72 720 Tm <00010002> Tj 0 -20 Td <001000110012> Tj 0 -20 Td <00200021> Tj /F1 14 Tf 0 -20 Td (\\244100) Tj ET\n");

        return AssembleClassicPdf("1.7",
        [
            (1, Ascii("<< /Type /Catalog /Pages 2 0 R >>")),
            (2, Ascii("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>")),
            (3, Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F0 4 0 R /F1 6 0 R >> >> /Contents 7 0 R >>")),
            (4, Ascii("<< /Type /Font /Subtype /Type0 /BaseFont /CustomCJK /Encoding /Identity-H /ToUnicode 5 0 R >>")),
            (5, WrapStream($"<< /Length {cmapBytes.Length} >>", cmapBytes)),
            (6, Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [ 164 /Euro ] >> >>")),
            (7, WrapStream($"<< /Length {content.Length} >>", content))
        ]);
    }

    private static byte[] BuildDeterministicWordsAndImagesPdf()
    {
        byte[] rgb4x4 = new byte[4 * 4 * 3];
        byte[] alpha4x4 = new byte[4 * 4];
        for (int i = 0; i < 16; i++)
        {
            rgb4x4[i * 3] = 15; rgb4x4[i * 3 + 1] = 108; rgb4x4[i * 3 + 2] = 189;
            alpha4x4[i] = (byte)(i < 8 ? 128 : 255);
        }
        byte[] rgbZlib = CompressZlib(rgb4x4);
        byte[] alphaZlib = CompressZlib(alpha4x4);

        byte[] samplePng = OoxmlTestFixtures.CreateDeterministicPng(8, 8);
        Assert.IsTrue(PureManagedImageCodec.TryDecodePngOrBmp(samplePng, out DecodedRgbaImage? dec));
        byte[] jpegBytes = PureManagedImageCodec.EncodeJpeg(dec!, 85);

        byte[] formStream = Encoding.ASCII.GetBytes("BT /F1 11 Tf 1 0 0 1 10 10 Tm (InsideForm) Tj ET\n");
        byte[] pageContent = Encoding.ASCII.GetBytes(
            "BT /F1 12 Tf 1 0 0 1 72 700 Tm (Hello World) Tj ET\n" +
            "q 1 0 0 1 100 600 cm /Fm1 Do Q\n" +
            "q 120 0 0 80 50 400 cm /Im1 Do Q\n" +
            "q 90 0 0 90 220 400 cm /Im2 Do Q\n");

        return AssembleClassicPdf("1.7",
        [
            (1, Ascii("<< /Type /Catalog /Pages 2 0 R >>")),
            (2, Ascii("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>")),
            (3, Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 595 842 ] /Resources << /Font << /F1 4 0 R >> /XObject << /Fm1 5 0 R /Im1 7 0 R /Im2 8 0 R >> >> /Contents 9 0 R >>")),
            (4, Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>")),
            (5, WrapStream($"<< /Type /XObject /Subtype /Form /BBox [ 0 0 200 40 ] /Resources << /Font << /F1 4 0 R >> >> /Length {formStream.Length} >>", formStream)),
            (6, WrapStream($"<< /Type /XObject /Subtype /Image /Width 4 /Height 4 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode /Length {alphaZlib.Length} >>", alphaZlib)),
            (7, WrapStream($"<< /Type /XObject /Subtype /Image /Width 4 /Height 4 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /SMask 6 0 R /Length {rgbZlib.Length} >>", rgbZlib)),
            (8, WrapStream($"<< /Type /XObject /Subtype /Image /Width 8 /Height 8 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpegBytes.Length} >>", jpegBytes)),
            (9, WrapStream($"<< /Length {pageContent.Length} >>", pageContent))
        ]);
    }

    private static byte[] BuildDeterministicEncryptedPdf(
        int version, int revision, int keyBits, string stmMethod, string strMethod, bool encryptMetadata,
        string userPwd, string ownerPwd, string pageText, string title)
    {
        byte[] fileId = [0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80, 0x90, 0xA0, 0xB0, 0xC0, 0xD0, 0xE0, 0xF0, 0x01];
        PdfEncryptParams ep = PdfSecurityHandler.CreateTestEncryptParams(
            version, revision, keyBits, userPwd, ownerPwd, -3904, fileId, encryptMetadata, stmMethod, strMethod, out _);
        PdfSecurityHandler enc = PdfSecurityHandler.Create(ep, userPwd);

        byte[] plainStream = CompressZlib(Encoding.ASCII.GetBytes($"BT /F1 12 Tf 72 720 Td ({pageText}) Tj ET\n"));
        byte[] cipherStream = enc.EncryptStream(plainStream, objectNumber: 5, generationNumber: 0);
        byte[] cipherTitle = enc.EncryptString(Encoding.ASCII.GetBytes(title), objectNumber: 6, generationNumber: 0);

        var encDictSb = new StringBuilder();
        encDictSb.Append(CultureInfo.InvariantCulture, $"<< /Filter /Standard /V {version} /R {revision} /Length {keyBits} /P {ep.Permissions}");
        encDictSb.Append(" /O <").Append(Convert.ToHexString(ep.OwnerEntry)).Append('>');
        encDictSb.Append(" /U <").Append(Convert.ToHexString(ep.UserEntry)).Append('>');
        if (ep.OwnerEncKey is not null) encDictSb.Append(" /OE <").Append(Convert.ToHexString(ep.OwnerEncKey)).Append('>');
        if (ep.UserEncKey is not null) encDictSb.Append(" /UE <").Append(Convert.ToHexString(ep.UserEncKey)).Append('>');
        if (ep.PermsEntry is not null) encDictSb.Append(" /Perms <").Append(Convert.ToHexString(ep.PermsEntry)).Append('>');
        if (!encryptMetadata) encDictSb.Append(" /EncryptMetadata false");
        if (version >= 4)
        {
            encDictSb.Append(CultureInfo.InvariantCulture,
                $" /CF << /StdCF << /CFM /{stmMethod} /AuthEvent /DocOpen /Length {keyBits / 8} >> >> /StmF /StdCF /StrF /StdCF");
        }
        encDictSb.Append(" >>");

        string trailerExtra = $"/Encrypt 7 0 R /Info 6 0 R /ID [ <{Convert.ToHexString(fileId)}> <{Convert.ToHexString(fileId)}> ]";
        return AssembleClassicPdf(version >= 5 ? "2.0" : "1.7",
        [
            (1, Ascii("<< /Type /Catalog /Pages 2 0 R >>")),
            (2, Ascii("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>")),
            (3, Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>")),
            (4, Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>")),
            (5, WrapStream($"<< /Filter /FlateDecode /Length {cipherStream.Length} >>", cipherStream)),
            (6, Ascii($"<< /Title <{Convert.ToHexString(cipherTitle)}> >>")),
            (7, Ascii(encDictSb.ToString()))
        ], trailerExtra);
    }

    private static byte[] EncodeLzwDeterministic(string ascii, int earlyChange)
    {
        var dict = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < 256; i++) dict[((char)i).ToString()] = i;
        int nextCode = 258;
        int codeSize = 9;
        var bits = new List<bool>();
        void Emit(int code, int width) { for (int b = width - 1; b >= 0; b--) bits.Add(((code >> b) & 1) != 0); }

        Emit(256, codeSize); // Clear
        string w = string.Empty;
        foreach (char c in ascii)
        {
            string wc = w + c;
            if (dict.ContainsKey(wc)) w = wc;
            else
            {
                Emit(dict[w], codeSize);
                if (nextCode < 4096)
                {
                    dict[wc] = nextCode++;
                    int threshold = (1 << codeSize) - (earlyChange != 0 ? 1 : 0);
                    if (nextCode >= threshold && codeSize < 12) codeSize++;
                }
                w = c.ToString();
            }
        }
        if (w.Length > 0) Emit(dict[w], codeSize);
        Emit(257, codeSize); // EOD

        byte[] bytes = new byte[(bits.Count + 7) / 8];
        for (int i = 0; i < bits.Count; i++)
            if (bits[i]) bytes[i >> 3] |= (byte)(1 << (7 - (i & 7)));
        return bytes;
    }

    private static byte[] AssembleClassicPdf(string version, (int Id, byte[] Body)[] objects, string? trailerExtra = null)
    {
        using var ms = new MemoryStream();
        WriteAscii(ms, $"%PDF-{version}\n%\xE2\xE3\xCF\xD3\n");
        var offs = new SortedDictionary<int, long>();
        int maxId = 0;
        foreach ((int id, byte[] body) in objects)
        {
            offs[id] = ms.Position;
            if (id > maxId) maxId = id;
            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{id} 0 obj\n"));
            ms.Write(body);
            WriteAscii(ms, "\nendobj\n");
        }
        long xrefPos = ms.Position;
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"xref\n0 {maxId + 1}\n0000000000 65535 f \n"));
        for (int i = 1; i <= maxId; i++)
            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{(offs.TryGetValue(i, out long o) ? o : 0):D10} 00000 n \n"));
        string extra = string.IsNullOrEmpty(trailerExtra) ? string.Empty : " " + trailerExtra;
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"trailer\n<< /Size {maxId + 1} /Root 1 0 R{extra} >>\nstartxref\n{xrefPos}\n%%EOF\n"));
        return ms.ToArray();
    }

    private static byte[] WrapStream(string dict, byte[] streamBytes)
    {
        using var ms = new MemoryStream();
        WriteAscii(ms, dict + "\nstream\n");
        ms.Write(streamBytes);
        WriteAscii(ms, "\nendstream");
        return ms.ToArray();
    }

    private static void WriteStreamObj(MemoryStream ms, int id, string dict, byte[] streamBytes)
    {
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{id} 0 obj\n"));
        ms.Write(WrapStream(dict, streamBytes));
        WriteAscii(ms, "\nendobj\n");
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);
    private static void WriteAscii(Stream s, string text) => s.Write(Encoding.ASCII.GetBytes(text));
}
