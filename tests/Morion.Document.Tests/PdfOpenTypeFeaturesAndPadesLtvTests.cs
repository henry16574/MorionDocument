using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 OpenType GSUB（tnum/smcp/onum/zero）、GPOS Mark-to-Base 變音定位、合成小型大寫與 PAdES LTV（DSS/VRI/DocTimeStamp）。
/// </summary>
[TestClass]
public sealed class PdfOpenTypeFeaturesAndPadesLtvTests
{
    /// <summary>
    /// 測試含 GSUB 與 GPOS Mark-to-Base 的字型渲染時應正確替換字形並輸出變音位移（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_FontWithGsubAndMarkBase_When_RenderedWithOpenTypeFeatures_Then_SubstitutesGlyphsAndEmitsMarkOffset()
    {
        // Arrange
        byte[] ttf = BuildSyntheticTtfWithGsubAndGpos();
        bool parsedOk = TryParse(ttf, out ParsedTrueTypeFont? parsed);

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .RegisterFont("OtPro", ttf)
            .Compose(c => c.Text(t =>
                t.Span("0A\u0301")
                 .FontFamily("OtPro")
                 .OpenTypeFeatures(PdfOpenTypeFeatures.SlashedZero | PdfOpenTypeFeatures.MarkPositioning)))
            .ToBytes();

        // Assert
        Assert.IsTrue(parsedOk);
        Assert.IsNotNull(parsed);
        ushort zeroGid = parsed.GetGlyphId('0');
        Assert.IsTrue(parsed.FeatureTable.TrySubstituteGid("zero", zeroGid, out ushort slashedGid));
        Assert.AreNotEqual(zeroGid, slashedGid);
        ushort aGid = parsed.GetGlyphId('A');
        ushort acuteGid = parsed.GetGlyphId('\u0301');
        Assert.IsTrue(parsed.FeatureTable.TryGetMarkOffset(aGid, acuteGid, out short dx, out short dy));
        Assert.AreEqual((short)100, dx);
        Assert.AreEqual((short)300, dy);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.AreEqual(1, doc.PageCount);
        PdfReaderPage page = doc.GetPage(1);
        Assert.IsTrue(page.PageDict.TryGet("Contents", out PdfObject? rawContents));
        byte[] content = doc.GetStreamBytes(doc.ResolveStream(rawContents)!);
        string ops = Encoding.Latin1.GetString(content);
        Assert.IsTrue(ops.Contains("Ts", StringComparison.Ordinal));
        Assert.IsTrue(ops.Contains("TJ", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試無內建 smcp 表的字型啟用 SmallCaps 時應以 78% 字級合成小型大寫字母（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_FontWithoutSmcpLookup_When_SmallCapsEnabled_Then_ScalesLowercaseAt78Percent()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Text(t =>
                t.Span("Abc")
                 .FontSize(10.0)
                 .OpenTypeFeatures(PdfOpenTypeFeatures.SmallCaps)));

        // Act
        byte[] pdf = builder.ToBytes();

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        PdfReaderPage page = doc.GetPage(1);
        Assert.IsTrue(page.PageDict.TryGet("Contents", out PdfObject? rawContents));
        byte[] content = doc.GetStreamBytes(doc.ResolveStream(rawContents)!);
        string ops = Encoding.Latin1.GetString(content);
        Assert.IsTrue(ops.Contains("10 Tf (A) Tj", StringComparison.Ordinal));
        Assert.IsTrue(ops.Contains("7.8 Tf (BC) Tj", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試已簽章 PDF 附加 /DSS 驗證資料與文件時間戳記後，InspectPdfLtv 應回報完整 LTV 狀態（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_SignedPdf_When_DssAndDocTimeStampAppended_Then_InspectPdfLtvReportsFullLtv()
    {
        // Arrange
        byte[] unsignedPdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("PAdES LTV Contract"))
            .AddParagraph("Legally binding contract body")
            .ToBytes();
        byte[] fakeCmsSig = [0x30, 0x80, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x07, 0x02];
        byte[] signedPdf = MorionDocument.PrepareAndSignPdf(
            unsignedPdf,
            new PdfDigitalSignatureOptions { FieldName = "ApprovalSig", SignerName = "Morion CA" },
            _ => fakeCmsSig);
        var ltvData = new PdfLtvValidationData { SignatureBytesForVri = fakeCmsSig };
        ltvData.Certificates.Add([0x30, 0x82, 0x01, 0x01]);
        ltvData.OcspResponses.Add([0x30, 0x82, 0x00, 0x40]);
        ltvData.Crls.Add([0x30, 0x82, 0x00, 0x55]);
        byte[] tsaToken = [0x30, 0x82, 0x00, 0x22, 0xAA, 0xBB, 0xCC, 0xDD];

        // Act
        byte[] dssPdf = MorionDocument.AppendPdfLtvValidationData(signedPdf, ltvData);
        byte[] ltvPdf = MorionDocument.AppendPdfDocumentTimestamp(
            dssPdf,
            new PdfDocumentTimestampOptions { FieldName = "DocTS1", ReserveBytes = 512 },
            _ => tsaToken);
        PdfLtvInspectionInfo info = MorionDocument.InspectPdfLtv(ltvPdf);

        // Assert
        Assert.IsTrue(info.HasDss);
        Assert.AreEqual(1, info.CertificateCount);
        Assert.AreEqual(1, info.OcspCount);
        Assert.AreEqual(1, info.CrlCount);
        Assert.AreEqual(1, info.VriEntryCount);
#pragma warning disable CA5350
        string expectedVri = Convert.ToHexString(SHA1.HashData(fakeCmsSig));
#pragma warning restore CA5350
        Assert.AreEqual(expectedVri, info.VriHashes[0]);
        Assert.AreEqual(1, info.DocumentTimestampCount);
        Assert.IsTrue(info.IsLtvEnabled);
    }

    private static bool TryParse(byte[] otfOrTtf, out ParsedTrueTypeFont? font) =>
        TrueTypeFontParser.TryParse(otfOrTtf, 0, out font);

    private static byte[] BuildSyntheticTtfWithGsubAndGpos()
    {
        // Map '0'(48)->gid1, 'A'(65)->gid2, '\u0301'(769)->gid3, slashedZero->gid4
        byte[] head = new byte[54];
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18, 2), 1000);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42, 2), 800);

        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6, 2), -200);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34, 2), 5);

        byte[] maxp = new byte[6];
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0, 4), 0x00010000u);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4, 2), 5);

        byte[] hmtx = new byte[20];
        for (int g = 0; g < 5; g++)
            BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(g * 4, 2), 600);

        byte[] loca = new byte[12]; // 6 uint16 offsets = 0
        byte[] glyf = new byte[4];

        // Cmap format 4: 48->1, 65->2, 769->3
        byte[] cmap = new byte[4 + 8 + 16 + 4 * 2 * 4];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4, 2), 3);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8, 4), 12);
        int sub = 12;
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub, 2), 4);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub + 2, 2), 16 + 32);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub + 6, 2), 8); // 4 segs * 2
        int endO = sub + 14;
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endO, 2), 48);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endO + 2, 2), 65);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endO + 4, 2), 769);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endO + 6, 2), 0xFFFF);
        int startO = endO + 10;
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startO, 2), 48);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startO + 2, 2), 65);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startO + 4, 2), 769);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startO + 6, 2), 0xFFFF);
        int deltaO = startO + 8;
        BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaO, 2), 1 - 48);
        BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaO + 2, 2), 2 - 65);
        BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaO + 4, 2), 3 - 769);
        BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaO + 6, 2), 1);

        // GSUB: zero (gid 1 -> gid 4 via SingleSubst Format 1 delta +3)
        byte[] gsub = BuildSingleSubstGsub("zero", sourceGid: 1, delta: 3);

        // GPOS: mark (base gid 2 anchor (300,700), mark gid 3 anchor (200,400) => dx=100, dy=300)
        byte[] gpos = BuildMarkBaseGpos(baseGid: 2, baseX: 300, baseY: 700, markGid: 3, markX: 200, markY: 400);

        return PdfSvgWebPAndOtfCffTests.AssembleSfnt(0x00010000u,
        [
            ("GPOS", gpos), ("GSUB", gsub), ("cmap", cmap), ("glyf", glyf),
            ("head", head), ("hhea", hhea), ("hmtx", hmtx), ("loca", loca), ("maxp", maxp)
        ]);
    }

    private static byte[] BuildSingleSubstGsub(string tag, ushort sourceGid, short delta)
    {
        // Header (10) + FeatureList (14) + LookupList (18)
        byte[] buf = new byte[44];
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), 10); // FeatureList offset
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(8, 2), 24); // LookupList offset

        // FeatureList at 10: count=1, tag, featOffset=8 -> at 18: lookupParams=0, lookupCount=1, idx=0
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(10, 2), 1);
        Encoding.ASCII.GetBytes(tag).CopyTo(buf.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(16, 2), 8);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(20, 2), 1); // lookupCount=1

        // LookupList at 24: count=1, lookupOff=4 -> at 28: type=1, flag=0, subCount=1, subOff=8 -> at 36: fmt=1, covOff=6, delta
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(24, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(26, 2), 4);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(28, 2), 1); // LookupType 1
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(32, 2), 1); // SubtableCount 1
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(34, 2), 8);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(36, 2), 1); // Format 1
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(38, 2), 6); // Cov off -> 42? Wait: sub is at 36, covOff=6 -> 42 only has 2 bytes! Extend buf!
        Array.Resize(ref buf, 48);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(40, 2), delta);
        // Coverage Format 1 at 42: fmt=1, count=1, gid=sourceGid
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(42, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(44, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(46, 2), sourceGid);
        return buf;
    }

    private static byte[] BuildMarkBaseGpos(ushort baseGid, short baseX, short baseY, ushort markGid, short markX, short markY)
    {
        byte[] buf = new byte[84];
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), 10); // FeatureList
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(8, 2), 24); // LookupList

        // FeatureList at 10
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(10, 2), 1);
        Encoding.ASCII.GetBytes("mark").CopyTo(buf.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(16, 2), 8);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(20, 2), 1);

        // LookupList at 24 -> Lookup at 28 -> Subtable Format 1 at 36
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(24, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(26, 2), 4);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(28, 2), 4); // LookupType 4 (MarkToBase)
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(32, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(34, 2), 8);

        // MarkBasePos Format 1 starts at 36 (offsets relative to 36):
        // +0 fmt=1, +2 markCovOff=12 (abs 48), +4 baseCovOff=18 (abs 54), +6 classCount=1, +8 markArrOff=24 (abs 60), +10 baseArrOff=36 (abs 72)
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(36, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(38, 2), 12);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(40, 2), 18);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(42, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(44, 2), 24);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(46, 2), 36);

        // MarkCoverage at 48 (6 bytes): fmt=1, count=1, markGid
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(48, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(50, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(52, 2), markGid);

        // BaseCoverage at 54 (6 bytes): fmt=1, count=1, baseGid
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(54, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(56, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(58, 2), baseGid);

        // MarkArray at 60: count=1, class=0, anchorOff=6 (abs 66): fmt=1, x, y
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(60, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(62, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(64, 2), 6);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(66, 2), 1);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(68, 2), markX);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(70, 2), markY);

        // BaseArray at 72: baseCount=1, anchorOff=4 (abs 76): fmt=1, x, y
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(72, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(74, 2), 4);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(76, 2), 1);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(78, 2), baseX);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(80, 2), baseY);

        return buf;
    }
}
