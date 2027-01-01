using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 SVG（style/symbol/use/pattern）渲染及純託管無損 WebP VP8L Alpha 解碼與 .otf CFF 字型嵌入。
/// </summary>
[TestClass]
public sealed class PdfSvgWebPAndOtfCffTests
{
    /// <summary>
    /// 測試包含 CSS 樣式、symbol/use 與 pattern 磚貼的 SVG 渲染至 PDF 時應輸出正確裁切與向量串流（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithCssStyleSymbolUseAndPattern_When_RenderedToPdf_Then_EmitsClippedTiledVectorStreams()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 200 100">
              <defs>
                <style>
                  /* CSS comment should be ignored cleanly */
                  #badgeBg { stroke: #112233; stroke-width: 2; }
                  .accentRect { fill: #2563EB; }
                </style>
                <pattern id="gridPat" width="20" height="20" patternUnits="userSpaceOnUse">
                  <rect x="0" y="0" width="10" height="10" fill="#10B981" />
                </pattern>
                <symbol id="starMark" viewBox="0 0 20 20">
                  <circle cx="10" cy="10" r="8" class="accentRect" />
                </symbol>
              </defs>
              <rect id="badgeBg" x="10" y="10" width="80" height="40" fill="url(#gridPat)" />
              <use href="#starMark" x="110" y="15" width="40" height="40" />
            </svg>
            """;

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .Compose(c => c.Svg(svg, 200.0, 100.0))
            .ToBytes();

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.AreEqual(1, doc.PageCount);
        string raw = Encoding.Latin1.GetString(pdf);
        Assert.IsTrue(raw.Contains("%PDF-", StringComparison.Ordinal));
        PdfReaderPage page = doc.GetPage(1);
        Assert.IsTrue(page.PageDict.TryGet("Contents", out PdfObject? rawContents));
        byte[] content = doc.GetStreamBytes(doc.ResolveStream(rawContents)!);
        string ops = Encoding.Latin1.GetString(content);
        Assert.IsTrue(ops.Contains("W n", StringComparison.Ordinal));
        Assert.IsTrue(ops.Contains("2 0 0 2", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試含 Alpha 透明通道的無損 VP8L WebP 嵌入 PDF 時應正確解碼像素並輸出 /SMask（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_LosslessVp8LWebPWithAlpha_When_EmbeddedInPdf_Then_DecodesPixelsAndEmitsSMask()
    {
        // Arrange
        byte[] webp = BuildDeterministicUniformLosslessVp8L(2, 2, r: 0x1E, g: 0x90, b: 0xFF, a: 0x80, wrapInVp8X: true);

        // Act
        bool isWebP = PureManagedImageCodec.IsWebP(webp);
        bool decodedOk = PureManagedImageCodec.TryDecodePngOrBmp(webp, out DecodedRgbaImage? decoded);
        byte[] pdf = MorionDocument.CreatePdf()
            .Compose(c => c.Image(webp))
            .ToBytes();

        // Assert
        Assert.IsTrue(isWebP);
        Assert.IsTrue(decodedOk);
        Assert.IsNotNull(decoded);
        Assert.AreEqual(2, decoded.Width);
        Assert.AreEqual(2, decoded.Height);
        Assert.IsTrue(decoded.HasNonOpaqueAlpha);
        Assert.AreEqual(0x1E, decoded.RgbaPixels[0]);
        Assert.AreEqual(0x90, decoded.RgbaPixels[1]);
        Assert.AreEqual(0xFF, decoded.RgbaPixels[2]);
        Assert.AreEqual(0x80, decoded.RgbaPixels[3]);
        string pdfAscii = Encoding.Latin1.GetString(pdf);
        Assert.IsTrue(pdfAscii.Contains("/Subtype /Image", StringComparison.Ordinal));
        Assert.IsTrue(pdfAscii.Contains("/SMask", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試有損 VP8 WebP 標頭呼叫無損解碼時應安全讀取尺寸並回傳 false 不拋例外（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_Vp8LossyWebPHeader_When_TryDecodePngOrBmpCalled_Then_InspectsDimensionsAndReturnsFalseSafely()
    {
        // Arrange
        byte[] vp8 = new byte[30];
        "RIFF"u8.CopyTo(vp8);
        BinaryPrimitives.WriteUInt32LittleEndian(vp8.AsSpan(4, 4), 22);
        "WEBP"u8.CopyTo(vp8.AsSpan(8, 4));
        "VP8 "u8.CopyTo(vp8.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(vp8.AsSpan(16, 4), 10);
        vp8[23] = 0x9D; vp8[24] = 0x01; vp8[25] = 0x2A;
        BinaryPrimitives.WriteUInt16LittleEndian(vp8.AsSpan(26, 2), 4);
        BinaryPrimitives.WriteUInt16LittleEndian(vp8.AsSpan(28, 2), 4);

        // Act
        bool inspected = PureManagedImageCodec.TryInspectDimensions(vp8, out OoxmlImageInfo info);
        bool decodedLossless = PureManagedImageCodec.TryDecodePngOrBmp(vp8, out _);

        // Assert
        Assert.IsTrue(inspected);
        Assert.AreEqual(OoxmlImageFormat.WebP, info.Format);
        Assert.AreEqual(4, info.WidthPx);
        Assert.AreEqual(4, info.HeightPx);
        Assert.IsFalse(decodedLossless);
    }

    /// <summary>
    /// 測試含 OTTO CFF 外框的 OpenType 字型嵌入 PDF 時應輸出 CIDFontType0 與 FontFile3（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_OttoCffSfntFont_When_EmbeddedInPdf_Then_EmitsCidFontType0AndFontFile3()
    {
        // Arrange
        byte[] otf = BuildSyntheticOttoCffFont("TestOttoCff");

        // Act
        bool parsedOk = TrueTypeFontParser.TryParse(otf, 0, out ParsedTrueTypeFont? parsed);
        byte[] pdf = MorionDocument.CreatePdf()
            .RegisterFont("OttoDemo", otf)
            .Compose(c => c.Text(t => t.Span("AB").FontFamily("OttoDemo")))
            .ToBytes();

        // Assert
        Assert.IsTrue(parsedOk);
        Assert.IsNotNull(parsed);
        Assert.IsTrue(parsed.IsCffOpenType);
        Assert.AreEqual("TestOttoCff", parsed.PostScriptName);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        PdfReaderPage page = doc.GetPage(1);
        Assert.IsTrue(page.EffectiveResources.TryGet("Font", out PdfObject? rawFonts));
        PdfDict? fonts = doc.ResolveDict(rawFonts);
        Assert.IsNotNull(fonts);
        bool foundCff = false;
        foreach (PdfObject fRef in fonts.Entries.Values)
        {
            if (doc.ResolveDict(fRef) is not { } fDict) continue;
            if (fDict.TryGet("DescendantFonts", out PdfObject? rawDesc) && doc.ResolveArray(rawDesc) is { Count: > 0 } descArr &&
                doc.ResolveDict(descArr[0]) is { } cidDict &&
                cidDict.GetName("Subtype") == "CIDFontType0" &&
                cidDict.TryGet("FontDescriptor", out PdfObject? rawFd) && doc.ResolveDict(rawFd) is { } fd &&
                fd.TryGet("FontFile3", out PdfObject? rawFf3) && doc.ResolveStream(rawFf3) is { } ff3Stm &&
                ff3Stm.Dict.GetName("Subtype") == "CIDFontType0C")
            {
                foundCff = true;
                break;
            }
        }
        Assert.IsTrue(foundCff);
    }

    private static byte[] BuildDeterministicUniformLosslessVp8L(
        int width, int height, byte r, byte g, byte b, byte a, bool wrapInVp8X)
    {
        var bw = new LsbBitWriter();
        bw.WriteBits(width - 1, 14);
        bw.WriteBits(height - 1, 14);
        bw.WriteBits(1, 1); // alpha_is_used = true
        bw.WriteBits(0, 3); // version = 0
        bw.WriteBits(0, 1); // no transforms
        bw.WriteBits(0, 1); // no color cache
        bw.WriteBits(0, 1); // no meta prefix codes

        // Write 5 simple 1-symbol Huffman trees (G, R, B, A, Dist)
        void WriteSingleSymTree(int sym)
        {
            bw.WriteBits(1, 1); // simple code
            bw.WriteBits(0, 1); // num_symbols - 1 = 0 (1 symbol)
            bw.WriteBits(1, 1); // isFirst8bits = 1
            bw.WriteBits(sym, 8);
        }

        WriteSingleSymTree(g);
        WriteSingleSymTree(r);
        WriteSingleSymTree(b);
        WriteSingleSymTree(a);
        WriteSingleSymTree(0);

        byte[] payloadBits = bw.ToArray();
        byte[] vp8lBody = new byte[1 + payloadBits.Length];
        vp8lBody[0] = 0x2F;
        payloadBits.CopyTo(vp8lBody.AsSpan(1));

        using var ms = new MemoryStream();
        ms.Write("RIFF"u8);
        ms.Write(stackalloc byte[4]); // placeholder size
        ms.Write("WEBP"u8);

        if (wrapInVp8X)
        {
            ms.Write("VP8X"u8);
            Span<byte> len10 = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(len10, 10);
            ms.Write(len10);
            byte[] vp8x = new byte[10];
            vp8x[0] = 0x10; // Alpha bit
            vp8x[4] = (byte)(width - 1);
            vp8x[5] = (byte)((width - 1) >> 8);
            vp8x[7] = (byte)(height - 1);
            vp8x[8] = (byte)((height - 1) >> 8);
            ms.Write(vp8x);
        }

        ms.Write("VP8L"u8);
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(lenBytes, (uint)vp8lBody.Length);
        ms.Write(lenBytes);
        ms.Write(vp8lBody);
        if ((vp8lBody.Length & 1) != 0) ms.WriteByte(0);

        byte[] riff = ms.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(riff.AsSpan(4, 4), (uint)(riff.Length - 8));
        return riff;
    }

    private sealed class LsbBitWriter
    {
        private readonly List<byte> _bytes = [];
        private ulong _buf;
        private int _bits;

        public void WriteBits(int value, int count)
        {
            _buf |= ((ulong)value & ((1UL << count) - 1UL)) << _bits;
            _bits += count;
            while (_bits >= 8)
            {
                _bytes.Add((byte)(_buf & 0xFF));
                _buf >>= 8;
                _bits -= 8;
            }
        }

        public byte[] ToArray()
        {
            if (_bits > 0) _bytes.Add((byte)(_buf & 0xFF));
            return [.. _bytes];
        }
    }

    internal static byte[] BuildSyntheticOttoCffFont(string psName)
    {
        // Minimal valid "OTTO" CFF SFNT mapping 'A'(65)->gid1, 'B'(66)->gid2, ' '(32)->gid3
        byte[] head = new byte[54];
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18, 2), 1000);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42, 2), 800);

        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6, 2), -200);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34, 2), 4);

        byte[] maxp = new byte[6];
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0, 4), 0x00005000u);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4, 2), 4);

        byte[] hmtx = new byte[16];
        for (int g = 0; g < 4; g++)
            BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(g * 4, 2), 600);

        // Simple Format 4 cmap: segments for ' '(32)->gid3, 'A'(65)..'B'(66)->gid1..2, sentinel FFFF
        byte[] cmap = new byte[4 + 8 + 16 + 3 * 2 * 4];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4, 2), 3);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8, 4), 12);
        int sub = 12;
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub, 2), 4);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub + 2, 2), 16 + 24);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub + 6, 2), 6); // 3 segments * 2
        int endOff = sub + 14;
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endOff, 2), 32);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endOff + 2, 2), 66);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endOff + 4, 2), 0xFFFF);
        int startOff = endOff + 8; // +2 pad
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startOff, 2), 32);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startOff + 2, 2), 65);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startOff + 4, 2), 0xFFFF);
        int deltaOff = startOff + 6;
        BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaOff, 2), 3 - 32);
        BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaOff + 2, 2), 1 - 65);
        BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaOff + 4, 2), 1);

        // Name table with NameId=6 (PostScriptName)
        byte[] psUtf16 = Encoding.BigEndianUnicode.GetBytes(psName);
        byte[] nameTbl = new byte[6 + 12 + psUtf16.Length];
        BinaryPrimitives.WriteUInt16BigEndian(nameTbl.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(nameTbl.AsSpan(4, 2), 18);
        BinaryPrimitives.WriteUInt16BigEndian(nameTbl.AsSpan(6, 2), 3);
        BinaryPrimitives.WriteUInt16BigEndian(nameTbl.AsSpan(8, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(nameTbl.AsSpan(10, 2), 0x0409);
        BinaryPrimitives.WriteUInt16BigEndian(nameTbl.AsSpan(12, 2), 6);
        BinaryPrimitives.WriteUInt16BigEndian(nameTbl.AsSpan(14, 2), (ushort)psUtf16.Length);
        psUtf16.CopyTo(nameTbl.AsSpan(18));

        byte[] cff = [0x01, 0x00, 0x04, 0x01, 0x00, 0x00, 0x00, 0x00]; // valid CFF header signature

        var tableList = new (string Tag, byte[] Data)[]
        {
            ("CFF ", cff), ("cmap", cmap), ("head", head), ("hhea", hhea),
            ("hmtx", hmtx), ("maxp", maxp), ("name", nameTbl)
        };
        return AssembleSfnt(0x4F54544Fu, tableList);
    }

    internal static byte[] AssembleSfnt(uint sfntVersion, (string Tag, byte[] Data)[] tables)
    {
        int headerSize = 12 + tables.Length * 16;
        int curOffset = headerSize;
        foreach ((_, byte[] d) in tables) curOffset += (d.Length + 3) & ~3;

        byte[] sfnt = new byte[curOffset];
        BinaryPrimitives.WriteUInt32BigEndian(sfnt.AsSpan(0, 4), sfntVersion);
        BinaryPrimitives.WriteUInt16BigEndian(sfnt.AsSpan(4, 2), (ushort)tables.Length);

        int dataPos = headerSize;
        for (int i = 0; i < tables.Length; i++)
        {
            (string tag, byte[] data) = tables[i];
            int rec = 12 + i * 16;
            Encoding.ASCII.GetBytes(tag).CopyTo(sfnt.AsSpan(rec, 4));
            BinaryPrimitives.WriteUInt32BigEndian(sfnt.AsSpan(rec + 8, 4), (uint)dataPos);
            BinaryPrimitives.WriteUInt32BigEndian(sfnt.AsSpan(rec + 12, 4), (uint)data.Length);
            data.CopyTo(sfnt.AsSpan(dataPos));
            dataPos += (data.Length + 3) & ~3;
        }
        return sfnt;
    }
}
