using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 OpenType GSUB (LookupType 2/4)、GPOS Mark-to-Mark (LookupType 6)、複雜文字整形（希伯來語/泰語/天城文）與 SVG 向量濾鏡陰影。
/// </summary>
[TestClass]
public sealed class PdfComplexScriptsAndSvgFiltersTests
{
    /// <summary>驗證 OpenType GSUB LookupType 2 (MultipleSubst) 在 ComplexScriptShaping 下可將單一字形展開為多字形序列。</summary>
    [TestMethod]
    public void Given_GsubMultipleSubstTable_When_ComplexScriptShapingEnabled_Then_ExpandsGlyphToSequence()
    {
        // Arrange
        byte[] gsub = BuildMultipleSubstGsub("ccmp", sourceGid: 1, replacementGids: [4, 5]);
        byte[] ttf = BuildSyntheticTtf([(0x41, 1)], glyphCount: 6, gsub: gsub, gpos: null);

        // Act
        ParsedTrueTypeFont parsed = TrueTypeFontParser.Parse(ttf);
        var mgr = PdfEmbeddedFontManager.Create(ttf, autoDiscoverSystemFont: false);
        string op = mgr.BuildPdfTextShowOperator("A", enableKerning: false, openTypeFeatures: PdfOpenTypeFeatures.ComplexScriptShaping);

        // Assert
        Assert.IsTrue(parsed.FeatureTable.HasAnyMultipleSubstitutions);
        StringAssert.Contains(op, "<00010002> Tj");
    }

    /// <summary>驗證 OpenType GSUB LookupType 4 (liga) 在啟用標準連字時將相鄰字形合併為連字 GID。</summary>
    [TestMethod]
    public void Given_GsubStandardLigatureTable_When_EnableLigaturesTrue_Then_ContractsSequenceToLigatureGid()
    {
        // Arrange
        byte[] gsub = BuildLigatureSubstGsub("liga", firstGid: 1, componentTail: [2], ligatureGid: 4);
        byte[] ttf = BuildSyntheticTtf([(0x66, 1), (0x69, 2)], glyphCount: 5, gsub: gsub, gpos: null);

        // Act
        var mgr = PdfEmbeddedFontManager.Create(ttf, autoDiscoverSystemFont: false);
        string op = mgr.BuildPdfTextShowOperator("fi", enableKerning: false, openTypeFeatures: PdfOpenTypeFeatures.None, enableLigatures: true);

        // Assert
        StringAssert.Contains(op, "<0001> Tj");
        Assert.IsFalse(op.Contains("<00010002>", StringComparison.Ordinal));
    }

    /// <summary>驗證 OpenType GSUB LookupType 4 (dlig) 僅在啟用 DiscretionaryLigatures 時合併隨選連字。</summary>
    [TestMethod]
    public void Given_GsubDiscretionaryLigatureTable_When_DiscretionaryLigaturesEnabled_Then_ContractsSequenceToLigatureGid()
    {
        // Arrange
        byte[] gsub = BuildLigatureSubstGsub("dlig", firstGid: 1, componentTail: [2], ligatureGid: 4);
        byte[] ttf = BuildSyntheticTtf([(0x63, 1), (0x74, 2)], glyphCount: 5, gsub: gsub, gpos: null);

        // Act
        var mgrWith = PdfEmbeddedFontManager.Create(ttf, autoDiscoverSystemFont: false);
        string opWithFlag = mgrWith.BuildPdfTextShowOperator("ct", enableKerning: false, openTypeFeatures: PdfOpenTypeFeatures.DiscretionaryLigatures);
        var mgrWithout = PdfEmbeddedFontManager.Create(ttf, autoDiscoverSystemFont: false);
        string opWithoutFlag = mgrWithout.BuildPdfTextShowOperator("ct", enableKerning: false, openTypeFeatures: PdfOpenTypeFeatures.None);

        // Assert
        StringAssert.Contains(opWithFlag, "<0001> Tj");
        StringAssert.Contains(opWithoutFlag, "<00010002> Tj");
    }

    /// <summary>驗證 OpenType GSUB LookupType 4 (akhn) 在 ComplexScriptShaping 下可合併合字音節序列。</summary>
    [TestMethod]
    public void Given_GsubAkhnLigatureTable_When_ComplexScriptShapingEnabled_Then_ContractsThreeGlyphSequence()
    {
        // Arrange
        byte[] gsub = BuildLigatureSubstGsub("akhn", firstGid: 1, componentTail: [2, 3], ligatureGid: 5);
        byte[] ttf = BuildSyntheticTtf([(0x0915, 1), (0x094D, 2), (0x0937, 3)], glyphCount: 6, gsub: gsub, gpos: null);

        // Act
        var mgr = PdfEmbeddedFontManager.Create(ttf, autoDiscoverSystemFont: false);
        string op = mgr.BuildPdfTextShowOperator("\u0915\u094D\u0937", enableKerning: false, openTypeFeatures: PdfOpenTypeFeatures.ComplexScriptShaping);

        // Assert
        StringAssert.Contains(op, "<0001> Tj");
    }

    /// <summary>驗證 OpenType GPOS LookupType 6 (mkmk) 可解析堆疊附標相對偏移並輸出垂直位移與水平調節。</summary>
    [TestMethod]
    public void Given_GposMarkToMarkTable_When_MarkToMarkEnabled_Then_AppliesStackedMarkAnchorOffset()
    {
        // Arrange
        byte[] gpos = BuildMarkToMarkGpos(baseMarkGid: 2, baseX: 250, baseY: 700, curMarkGid: 3, curX: 200, curY: 450);
        byte[] ttf = BuildSyntheticTtf([(0x0E01, 1), (0x0E34, 2), (0x0E48, 3)], glyphCount: 4, gsub: null, gpos: gpos);

        // Act
        ParsedTrueTypeFont parsed = TrueTypeFontParser.Parse(ttf);
        bool hasMkMk = parsed.FeatureTable.TryGetMarkToMarkOffset(2, 3, out short dx, out short dy);
        var mgr = PdfEmbeddedFontManager.Create(ttf, autoDiscoverSystemFont: false);
        string op = mgr.BuildPdfTextShowOperator("\u0E01\u0E34\u0E48", enableKerning: false, openTypeFeatures: PdfOpenTypeFeatures.MarkPositioning | PdfOpenTypeFeatures.MarkToMark, fontSizePt: 12.0);

        // Assert
        Assert.IsTrue(hasMkMk);
        Assert.AreEqual((short)50, dx);
        Assert.AreEqual((short)250, dy);
        // ISO 32000-1 §9.3.7: Ts takes unscaled text space points (0.25 em × 12 pt = 3 pt)
        StringAssert.Contains(op, "3 Ts");
        StringAssert.Contains(op, "0 Ts");
    }

    /// <summary>驗證希伯來語附帶 Niqqud 音符在 RTL 視覺重排時會保留「基字在前、音符在後」之字形簇完整性。</summary>
    [TestMethod]
    public void Given_HebrewWordWithNiqqud_When_ReorderedVisuallyRtl_Then_PreservesBaseThenMarkClusters()
    {
        // Arrange
        const string shalom = "\u05E9\u05B8\u05DC\u05D5\u05B9\u05DD";

        // Act
        string visual = PdfBiDiAndShapingEngine.ReorderVisualLine(shalom, PdfTextDirection.RightToLeft);

        // Assert
        Assert.AreEqual("\u05DD\u05D5\u05B9\u05DC\u05E9\u05B8", visual);
    }

    /// <summary>驗證泰語「異常順序（聲調先於上位母音）」經整形後可正規化並於無 mkmk 表時套用 +0.26em 堆疊抬升。</summary>
    [TestMethod]
    public void Given_ThaiReversedToneAndAboveVowel_When_ShapedAndRendered_Then_NormalizesOrderAndLiftsToneMark()
    {
        // Arrange
        const string abnormalThai = "\u0E01\u0E48\u0E34"; // ก + Mai Ek + Sara I
        byte[] ttf = BuildSyntheticTtf([(0x0E01, 1), (0x0E34, 2), (0x0E48, 3)], glyphCount: 4, gsub: null, gpos: null);

        // Act
        string normalized = PdfComplexScriptShaper.ShapeThai(abnormalThai);
        var mgr = PdfEmbeddedFontManager.Create(ttf, autoDiscoverSystemFont: false);
        string op = mgr.BuildPdfTextShowOperator(normalized, enableKerning: false, openTypeFeatures: PdfOpenTypeFeatures.MarkPositioning | PdfOpenTypeFeatures.MarkToMark, fontSizePt: 12.0);

        // Assert
        Assert.AreEqual("\u0E01\u0E34\u0E48", normalized);
        // ISO 32000-1 §9.3.7: Ts takes unscaled text space points (0.26 em × 12 pt = 3.12 pt)
        StringAssert.Contains(op, "3.12 Ts");
        StringAssert.Contains(op, "0 Ts");
    }

    /// <summary>驗證泰語多字節組合詞在自動斷行時不會將上位母音或聲調符號切斷至下一行。</summary>
    [TestMethod]
    public void Given_ThaiClusteredText_When_WrappingAtTightWidth_Then_DoesNotSplitCombiningClusterAcrossLines()
    {
        // Arrange
        var registry = PdfFontFamilyRegistry.Create(null, autoSystemFontEmbedding: false, [], requireEmbeddedFonts: false);
        const string thaiPhrase = "\u0E01\u0E34\u0E48 \u0E02\u0E35\u0E49";
        var richText = new Morion.Document.Pdf.Layout.PdfRichTextBuilder();
        richText.Span(thaiPhrase).FontSize(12.0);

        // Act
        List<Morion.Document.Pdf.Layout.PdfLayoutRichTextRenderer.WrappedRichLine> lines =
            Morion.Document.Pdf.Layout.PdfLayoutRichTextRenderer.WrapRichText(richText, maxWidthPt: 18.0, registry);

        // Assert
        Assert.IsTrue(lines.Count >= 2);
        Assert.IsFalse(PdfComplexScriptShaper.IsCombiningClusterMark(lines[1].Segments[0].Text[0]));
    }

    /// <summary>驗證天城文短母音 i-matra (U+093F) 與 Reph (U+0930 + U+094D) 經視覺整形後依音節規則重排。</summary>
    [TestMethod]
    public void Given_DevanagariIMatraAndReph_When_ShapingDevanagari_Then_ReordersIMatraPreBaseAndRephPostCore()
    {
        // Arrange
        const string kiAndRka = "\u0915\u093F \u0930\u094D\u0915"; // कि + र्क

        // Act
        string shaped = PdfComplexScriptShaper.ShapeDevanagari(kiAndRka);

        // Assert
        Assert.AreEqual("\u093F\u0915 \u0915\u0930\u094D", shaped);
    }

    /// <summary>驗證 SVG &lt;filter&gt;&lt;feDropShadow&gt; 會先輸出半透明向量陰影圖層再繪製本體圖形。</summary>
    [TestMethod]
    public void Given_SvgWithFeDropShadow_When_RenderedToPdf_Then_EmitsTranslucentShadowLayersBeforeShape()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 120 80">
              <defs>
                <filter id="cardShadow">
                  <feDropShadow dx="4" dy="5" stdDeviation="2" flood-color="#1E293B" flood-opacity="0.4" />
                </filter>
              </defs>
              <rect x="10" y="10" width="60" height="30" fill="#3B82F6" filter="url(#cardShadow)" />
            </svg>
            """;

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Svg(svg, 120.0, 80.0))
            .ToBytes();

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsTrue(doc.GetPage(1).PageDict.TryGet("Contents", out PdfObject? raw));
        string ops = Encoding.Latin1.GetString(doc.GetStreamBytes(doc.ResolveStream(raw)!));
        StringAssert.Contains(ops, "gs 1 0 0 1");
        StringAssert.Contains(ops, "cm");
    }

    /// <summary>驗證 SVG 組合濾鏡 (&lt;feOffset&gt; + &lt;feGaussianBlur&gt; + &lt;feFlood&gt;) 可正確產生向量陰影。</summary>
    [TestMethod]
    public void Given_SvgWithCompositeOffsetBlurFloodFilter_When_RenderedToPdf_Then_EmitsShadowPasses()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">
              <defs>
                <filter id="compShadow">
                  <feOffset dx="3" dy="4" />
                  <feGaussianBlur stdDeviation="1.5" />
                  <feFlood flood-color="#0F172A" flood-opacity="0.5" />
                </filter>
              </defs>
              <circle cx="50" cy="50" r="20" fill="#10B981" filter="url(#compShadow)" />
            </svg>
            """;

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Svg(svg, 100.0, 100.0))
            .ToBytes();

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsTrue(doc.GetPage(1).PageDict.TryGet("Contents", out PdfObject? raw));
        string ops = Encoding.Latin1.GetString(doc.GetStreamBytes(doc.ResolveStream(raw)!));
        StringAssert.Contains(ops, "gs 1 0 0 1 3 4 cm");
    }

    /// <summary>驗證 SVG 行內 CSS filter: drop-shadow(...) 可正確解析偏移、模糊半徑與 RGBA 顏色並輸出向量陰影。</summary>
    [TestMethod]
    public void Given_SvgWithCssDropShadow_When_RenderedToPdf_Then_EmitsShadowPasses()
    {
        // Arrange
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 60">
              <rect x="10" y="10" width="50" height="25" fill="#F59E0B" style="filter: drop-shadow(3px 5px 2px rgba(0, 0, 0, 0.35))" />
            </svg>
            """;

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Svg(svg, 100.0, 60.0))
            .ToBytes();

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsTrue(doc.GetPage(1).PageDict.TryGet("Contents", out PdfObject? raw));
        string ops = Encoding.Latin1.GetString(doc.GetStreamBytes(doc.ResolveStream(raw)!));
        StringAssert.Contains(ops, "gs 1 0 0 1 3 5 cm");
    }

    /// <summary>驗證在 PDF/A-1b 模式下包含陰影濾鏡之 SVG 會自動抑制半透明 ExtGState 並通過合規稽核。</summary>
    [TestMethod]
    public void Given_PdfA1bWithSvgDropShadow_When_AuditingConformance_Then_SuppressesOpacityAndPassesAudit()
    {
        // Arrange
        byte[] ttf = BuildSyntheticTtf([(0x41, 1)], glyphCount: 2, gsub: null, gpos: null);
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 60">
              <defs><filter id="s"><feDropShadow dx="3" dy="3" stdDeviation="1" flood-color="#000000" flood-opacity="0.4" /></filter></defs>
              <rect x="10" y="10" width="50" height="25" fill="#2563EB" filter="url(#s)" />
            </svg>
            """;

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .RegisterFont("EmbeddedSans", ttf)
            .WithPdfAConformance(PdfAConformanceLevel.PdfA1b)
            .Compose(c => c.Svg(svg, 100.0, 60.0))
            .ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA1b);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings));
    }

    private static byte[] BuildSyntheticTtf((int CodePoint, ushort Gid)[] cmapEntries, ushort glyphCount, byte[]? gsub, byte[]? gpos)
    {
        byte[] head = new byte[54];
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(18, 2), 1000);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(40, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(42, 2), 800);

        byte[] hhea = new byte[36];
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(4, 2), 800);
        BinaryPrimitives.WriteInt16BigEndian(hhea.AsSpan(6, 2), -200);
        BinaryPrimitives.WriteUInt16BigEndian(hhea.AsSpan(34, 2), glyphCount);

        byte[] maxp = new byte[6];
        BinaryPrimitives.WriteUInt32BigEndian(maxp.AsSpan(0, 4), 0x00010000u);
        BinaryPrimitives.WriteUInt16BigEndian(maxp.AsSpan(4, 2), glyphCount);

        byte[] hmtx = new byte[glyphCount * 4];
        for (int g = 0; g < glyphCount; g++)
            BinaryPrimitives.WriteUInt16BigEndian(hmtx.AsSpan(g * 4, 2), 600);

        byte[] loca = new byte[(glyphCount + 1) * 2];
        byte[] glyf = new byte[4];

        Array.Sort(cmapEntries, static (a, b) => a.CodePoint.CompareTo(b.CodePoint));
        int segCount = cmapEntries.Length + 1;
        byte[] cmap = new byte[4 + 8 + 16 + segCount * 2 * 4];
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(4, 2), 3);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteUInt32BigEndian(cmap.AsSpan(8, 4), 12);
        const int sub = 12;
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub, 2), 4);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub + 2, 2), (ushort)(16 + segCount * 8));
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(sub + 6, 2), (ushort)(segCount * 2));
        int endO = sub + 14;
        int startO = endO + segCount * 2 + 2;
        int deltaO = startO + segCount * 2;
        for (int i = 0; i < cmapEntries.Length; i++)
        {
            ushort cp = (ushort)cmapEntries[i].CodePoint;
            BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endO + i * 2, 2), cp);
            BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startO + i * 2, 2), cp);
            BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaO + i * 2, 2), (short)(cmapEntries[i].Gid - cp));
        }
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(endO + cmapEntries.Length * 2, 2), 0xFFFF);
        BinaryPrimitives.WriteUInt16BigEndian(cmap.AsSpan(startO + cmapEntries.Length * 2, 2), 0xFFFF);
        BinaryPrimitives.WriteInt16BigEndian(cmap.AsSpan(deltaO + cmapEntries.Length * 2, 2), 1);

        var tables = new List<(string Tag, byte[] Data)>
        {
            ("cmap", cmap), ("glyf", glyf), ("head", head),
            ("hhea", hhea), ("hmtx", hmtx), ("loca", loca), ("maxp", maxp)
        };
        if (gsub is not null) tables.Add(("GSUB", gsub));
        if (gpos is not null) tables.Add(("GPOS", gpos));
        return PdfSvgV115WebPAndOtfCffTests.AssembleSfnt(0x00010000u, [.. tables]);
    }

    private static byte[] BuildMultipleSubstGsub(string tag, ushort sourceGid, ushort[] replacementGids)
    {
        // Subtable layout: format(2)=1, covOff(2)=10, seqCount(2)=1, seqOff(2)=14 -> Coverage(6) + Sequence(2 + 2*N)
        int covOff = 8;
        int seqOff = 14;
        int subLen = seqOff + 2 + replacementGids.Length * 2;
        byte[] buf = new byte[36 + subLen];
        WriteSingleFeatureLookupHeader(buf, tag, lookupType: 2, subtableOffsetFromStart: 36);

        int s = 36;
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s, 2), 1); // Format 1
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 2, 2), (ushort)covOff);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 4, 2), 1); // SequenceCount
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 6, 2), (ushort)seqOff);

        // Coverage Format 1 at s + 8
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + covOff, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + covOff + 2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + covOff + 4, 2), sourceGid);

        // Sequence table at s + 14
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + seqOff, 2), (ushort)replacementGids.Length);
        for (int i = 0; i < replacementGids.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + seqOff + 2 + i * 2, 2), replacementGids[i]);

        return buf;
    }

    private static byte[] BuildLigatureSubstGsub(string tag, ushort firstGid, ushort[] componentTail, ushort ligatureGid)
    {
        // Subtable: fmt(2)=1, covOff(2)=8, ligSetCount(2)=1, ligSetOff(2)=14 -> Coverage(6) + LigSet(4) + Lig(4 + 2*tailLen)
        const int covOff = 8;
        const int ligSetOff = 14;
        const int ligOffInSet = 4;
        int ligLen = 4 + componentTail.Length * 2;
        byte[] buf = new byte[36 + ligSetOff + ligSetOff + ligLen];
        WriteSingleFeatureLookupHeader(buf, tag, lookupType: 4, subtableOffsetFromStart: 36);

        int s = 36;
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 2, 2), covOff);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 4, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 6, 2), ligSetOff);

        // Coverage at s + 8
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + covOff, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + covOff + 2, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + covOff + 4, 2), firstGid);

        // LigatureSet at s + 14: count=1, ligOff=4 (at s+18)
        int setPos = s + ligSetOff;
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(setPos, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(setPos + 2, 2), ligOffInSet);

        int ligPos = setPos + ligOffInSet;
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(ligPos, 2), ligatureGid);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(ligPos + 2, 2), (ushort)(componentTail.Length + 1));
        for (int i = 0; i < componentTail.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(ligPos + 4 + i * 2, 2), componentTail[i]);

        return buf;
    }

    private static byte[] BuildMarkToMarkGpos(ushort baseMarkGid, short baseX, short baseY, ushort curMarkGid, short curX, short curY)
    {
        // Header+Feat+Lookup = 36 bytes, MarkMarkPosFormat1 starts at 36:
        // +0 fmt=1, +2 mark1CovOff=12, +4 mark2CovOff=18, +6 classCount=1, +8 mark1ArrOff=24, +10 mark2ArrOff=30
        // +12 Cov1(6), +18 Cov2(6), +24 Mark1Array(6 + Anchor1(6) at mark1Arr+6), +36 Mark2Array(4 + Anchor2(6) at mark2Arr+4)
        byte[] buf = new byte[84];
        WriteSingleFeatureLookupHeader(buf, "mkmk", lookupType: 6, subtableOffsetFromStart: 36);

        int s = 36;
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 2, 2), 12); // mark1CovOff
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 4, 2), 18); // mark2CovOff
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 6, 2), 1);  // markClassCount
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 8, 2), 24); // mark1ArrayOff
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 10, 2), 36); // mark2ArrayOff

        // Mark1 Coverage at s + 12 (attaching mark: curMarkGid)
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 12, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 14, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 16, 2), curMarkGid);

        // Mark2 Coverage at s + 18 (base mark: baseMarkGid)
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 18, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 20, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 22, 2), baseMarkGid);

        // Mark1Array at s + 24: count=1, record(class=0, anchorOff=6 -> s+30)
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 24, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 26, 2), 0);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 28, 2), 6);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 30, 2), 1); // Anchor fmt 1
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(s + 32, 2), curX);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(s + 34, 2), curY);

        // Mark2Array at s + 36: count=1, anchorOff=4 -> s+40
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 36, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 38, 2), 4);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(s + 40, 2), 1); // Anchor fmt 1
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(s + 42, 2), baseX);
        BinaryPrimitives.WriteInt16BigEndian(buf.AsSpan(s + 44, 2), baseY);

        return buf;
    }

    private static void WriteSingleFeatureLookupHeader(byte[] buf, string tag, ushort lookupType, ushort subtableOffsetFromStart)
    {
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), 10); // FeatureList at 10
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(8, 2), 24); // LookupList at 24

        // FeatureList at 10
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(10, 2), 1);
        Encoding.ASCII.GetBytes(tag).CopyTo(buf.AsSpan(12, 4));
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(16, 2), 8); // -> at 18
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(20, 2), 1); // lookupCount=1, idx=0 at 22

        // LookupList at 24 -> Lookup[0] at 28
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(24, 2), 1);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(26, 2), 4);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(28, 2), lookupType);
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(32, 2), 1); // subCount=1
        BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(34, 2), (ushort)(subtableOffsetFromStart - 28));
    }
}
