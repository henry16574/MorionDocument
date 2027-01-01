using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PdfBiDiKerningLigaturesAndFallbackTests
{
    /// <summary>
    /// 測試含 <c>kern</c> 表之 TrueType 字型於啟用字距微調時應縮減量測寬度並輸出 PDF <c>TJ</c> 微調陣列（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_TrueTypeFontWithKernTable_When_KerningEnabledVsDisabled_Then_EmitsTjArrayAndReducesMeasuredWidth()
    {
        // Arrange
        byte[] ttf = BuildSyntheticTtfWithKernAndFallback(
            "MorionKernFace",
            [(0x41, 1, 600), (0x56, 2, 600)],
            kernPairs: [(1, 2, -120)],
            gposPairs: null);
        var reg = PdfFontFamilyRegistry.Create(null, autoSystemFontEmbedding: false,
            [new PdfRegisteredFontFace("KernFace", ttf, Bold: false, Italic: false)], requireEmbeddedFonts: false);
        var ops = new StringBuilder();

        // Act
        double widthNoKern = reg.MeasureStyledTextWidthPt("AV", 20.0, "KernFace", false, false, false, enableKerning: false);
        double widthKern = reg.MeasureStyledTextWidthPt("AV", 20.0, "KernFace", false, false, false, enableKerning: true);
        reg.AppendStyledTextOperators(ops, "AV", 20.0, "KernFace", false, false, false, enableKerning: true);
        string opText = ops.ToString();

        // Assert
        Assert.AreEqual(24.0, widthNoKern, 0.01);
        Assert.AreEqual(21.6, widthKern, 0.01);
        Assert.IsTrue(opText.Contains("[ <", StringComparison.Ordinal) && opText.Contains("> 120 <", StringComparison.Ordinal) && opText.Contains("] TJ", StringComparison.Ordinal),
            $"Expected kerned TJ array with +120 adjustment, got: {opText}");
    }

    /// <summary>
    /// 測試 OpenType <c>GPOS</c> PairPos Format 1 字偶間距表能被正確解析並於 PDF 內容串流輸出 <c>TJ</c> 位移（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_OpenTypeGposPairPos_When_Parsed_Then_ExtractsPairAdjustmentAndRendersInPdf()
    {
        // Arrange
        byte[] gpos = BuildMinimalGposPairPosFormat1(leftGid: 1, rightGid: 2, xAdvanceDelta: -85);
        byte[] ttf = BuildSyntheticTtfWithKernAndFallback(
            "MorionGposFace",
            [(0x54, 1, 600), (0x6F, 2, 500)],
            kernPairs: null,
            gposPairs: gpos);

        // Act
        ParsedTrueTypeFont parsed = TrueTypeFontParser.Parse(ttf);
        byte[] pdf = MorionDocument.CreatePdf()
            .RegisterFont("GposFace", ttf)
            .Compose(r => r.Text(t => t.Span("To").FontFamily("GposFace").FontSize(18).EnableKerning(true)))
            .ToBytes();
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdf);
        string stream = ReadPageStreamAscii(reader, 1);

        // Assert
        Assert.IsTrue(parsed.HasKerningPairs);
        Assert.AreEqual(-85, parsed.GetKerningCodePointAdjustment1000('T', 'o'));
        Assert.IsTrue(stream.Contains("85", StringComparison.Ordinal) && stream.Contains("TJ", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試字型具備標準拉丁連字字形（fi、fl、ffi）且啟用連字時應自動替換為對應連字碼位（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_FontWithLigatureGlyphs_When_EnableLigatures_Then_SubstitutesStandardLigatures()
    {
        // Arrange
        byte[] ttf = BuildSyntheticTtfWithKernAndFallback(
            "MorionLigaFace",
            [
                (0x0066, 1, 350),
                (0x0069, 2, 300),
                (0x006C, 3, 300),
                (0xFB01, 4, 520),
                (0xFB02, 5, 520),
                (0xFB03, 6, 780)
            ],
            kernPairs: null,
            gposPairs: null);
        var reg = PdfFontFamilyRegistry.Create(null, false, [new PdfRegisteredFontFace("LigaFace", ttf, false, false)], false);
        var sb = new StringBuilder();

        // Act
        reg.AppendStyledTextOperators(sb, "office", 12.0, "LigaFace", false, false, false, enableKerning: false, enableLigatures: true);
        string shaped = PdfBiDiAndShapingEngine.ApplyLatinLigatures("office", cp => reg.TryResolve("LigaFace", false, false, out var slot) && slot!.Manager.CanEncodeChar(cp));
        string flOnly = PdfBiDiAndShapingEngine.ApplyLatinLigatures("flow", cp => reg.TryResolve("LigaFace", false, false, out var slot) && slot!.Manager.CanEncodeChar(cp));

        // Assert
        Assert.AreEqual("o\uFB03ce", shaped);
        Assert.AreEqual("\uFB02ow", flOnly);
    }

    /// <summary>
    /// 測試阿拉伯文連寫塑形與含數字括號之雙向文字（BiDi）視覺重排應套用正確脈絡字形與鏡像順序（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ArabicTextAndMixedBidiDigits_When_ShapedAndReordered_Then_AppliesContextualFormsLamAlefAndMirroring()
    {
        // Arrange
        const string arabicSource = "\u0645\u0631\u062D\u0628\u0627 \u0644\u0627";

        // Act
        string shaped = PdfBiDiAndShapingEngine.ShapeArabic(arabicSource);
        string visual = PdfBiDiAndShapingEngine.ReorderVisualLine("\uFEE3\uFEAE (123)", PdfTextDirection.RightToLeft);

        // Assert
        Assert.AreEqual("\uFEE3\uFEAE\uFEA3\uFE92\uFE8E \uFEFB", shaped);
        Assert.IsTrue(visual.Contains("123", StringComparison.Ordinal), $"Expected LTR number run preserved inside RTL line, got: {visual}");
        Assert.IsTrue(visual.IndexOf("123", StringComparison.Ordinal) < visual.IndexOf('\uFEAE'),
            $"Expected numeric LTR run ordered before RTL suffix in RTL paragraph visual order: {visual}");
    }

    /// <summary>
    /// 測試主要字型缺少特定字元（如希臘字母 Omega）時應自動切換至後備註冊字型輸出（反面缺字退回測試）
    /// </summary>
    [TestMethod]
    public void Given_MultiFamilyFontFallbackChain_When_PrimaryLacksGlyph_Then_UsesSecondaryRegisteredFont()
    {
        // Arrange
        byte[] primaryLatin = BuildSyntheticTtfWithKernAndFallback("PrimaryLatin", [(0x0041, 1, 550)], null, null);
        byte[] secondaryGreek = BuildSyntheticTtfWithKernAndFallback("SecondaryGreek", [(0x03A9, 1, 750)], null, null);
        var reg = PdfFontFamilyRegistry.Create(null, false,
        [
            new PdfRegisteredFontFace("PrimaryLatin", primaryLatin, false, false),
            new PdfRegisteredFontFace("SecondaryGreek", secondaryGreek, false, false)
        ], requireEmbeddedFonts: false);
        var sb = new StringBuilder();

        // Act
        reg.AppendStyledTextOperators(sb, "A\u03A9", 14.0, "PrimaryLatin", false, false, false,
            fallbackFamilies: ["SecondaryGreek"]);
        string pdfOps = sb.ToString();

        // Assert
        Assert.IsTrue(pdfOps.Contains("/FC1 ", StringComparison.Ordinal), "Expected primary /FC1 for 'A'");
        Assert.IsTrue(pdfOps.Contains("/FC2 ", StringComparison.Ordinal), "Expected fallback /FC2 for Omega");
    }

    /// <summary>
    /// 測試由右至左（RTL）排版容器與預設文字樣式繼承時，水平列項目應依右起順序排列（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_RtlScopeAndDefaultTextStyle_When_Composed_Then_CascadesStyleAndAlignsFromStart()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithDefaultTextStyle(s => s.FontSize(13).Color("#1E3A8A"))
            .Compose(root =>
            {
                root.ContentFromRightToLeft()
                    .Column(col =>
                    {
                        col.Item().AlignStart().Text(t => t.Span("\u0645\u0631\u062D\u0628\u0627 2026"));
        // Act
                        col.Item().Row(row =>
                        {
                            row.Spacing(10);
                            row.RelativeItem(1).Text(t => t.Span("ColFirst"));
                            row.RelativeItem(1).Text(t => t.Span("ColSecond"));
                        });
                    });
            })
            .ToBytes();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));
        PdfLayoutTextRun? first = null, second = null;
        foreach (PdfLayoutTextRun r in layout.TextRuns)
        {
            if (r.Text.Contains("ColFirst", StringComparison.Ordinal)) first = r;
            if (r.Text.Contains("ColSecond", StringComparison.Ordinal)) second = r;
        }

        // Assert
        Assert.AreEqual(1, doc.PageCount);
        Assert.IsNotNull(first);
        Assert.IsNotNull(second);
        Assert.IsTrue(first!.LeftPt > second!.LeftPt, $"Expected RTL Row to place ColFirst to the right of ColSecond ({first.LeftPt} > {second.LeftPt}).");
    }

    private static byte[] BuildMinimalGposPairPosFormat1(ushort leftGid, ushort rightGid, short xAdvanceDelta)
    {
        // Offsets from GPOS start:
        // 0..10: header (lookupListOff = 10)
        // 10..14: LookupList (count=1, offset=14-10=4)
        // 14..22: Lookup (type=2, flag=0, subCount=1, subOff=8)
        // 22..34: PairPosFormat1 (format=1, covOff=12, vf1=0x0004 (XAdvance), vf2=0, pairSetCount=1, pairSetOff=20)
        // 34..40: Coverage format=1 (count=1, leftGid)
        // 42..48: PairSet (count=1, rightGid, xAdvanceDelta)
        byte[] gpos = new byte[50];
        W16(gpos, 0, 1); W16(gpos, 2, 0);
        W16(gpos, 4, 10); W16(gpos, 6, 10); W16(gpos, 8, 10);
        W16(gpos, 10, 1); W16(gpos, 12, 4); // LookupList -> rel 4 = abs 14
        W16(gpos, 14, 2); W16(gpos, 16, 0); W16(gpos, 18, 1); W16(gpos, 20, 8); // Lookup -> rel 8 = abs 22
        W16(gpos, 22, 1); W16(gpos, 24, 12); W16(gpos, 26, 0x0004); W16(gpos, 28, 0); W16(gpos, 30, 1); W16(gpos, 32, 20);
        W16(gpos, 34, 1); W16(gpos, 36, 1); W16(gpos, 38, leftGid);
        W16(gpos, 42, 1); W16(gpos, 44, rightGid); WS16(gpos, 46, xAdvanceDelta);
        return gpos;
    }

    private static byte[] BuildSyntheticTtfWithKernAndFallback(
        string postScriptName,
        (int CodePoint, ushort Gid, ushort AdvanceWidth)[] mappings,
        (ushort Left, ushort Right, short Delta)[]? kernPairs,
        byte[]? gposPairs)
    {
        int numGlyphs = 1;
        foreach (var (_, gid, _) in mappings) numGlyphs = Math.Max(numGlyphs, gid + 1);

        var glyphs = new byte[numGlyphs][];
        var widths = new ushort[numGlyphs];
        widths[0] = 500;
        glyphs[0] = BuildSimpleGlyph(0, 0, 400, 700);
        for (int i = 1; i < numGlyphs; i++)
        {
            widths[i] = 500;
            glyphs[i] = BuildSimpleGlyph(20, 0, 460, 720);
        }
        foreach (var (_, gid, adv) in mappings) widths[gid] = adv;

        using var glyfMs = new MemoryStream();
        int[] offsets = new int[numGlyphs + 1];
        for (int i = 0; i < numGlyphs; i++)
        {
            offsets[i] = (int)glyfMs.Position;
            glyfMs.Write(glyphs[i]);
        }
        offsets[numGlyphs] = (int)glyfMs.Position;
        byte[] loca = new byte[offsets.Length * 4];
        for (int i = 0; i < offsets.Length; i++) W32(loca, i * 4, (uint)offsets[i]);

        byte[] head = new byte[54];
        W32(head, 0, 0x00010000u); W32(head, 12, 0x5F0F3CF5u); W16(head, 18, 1000);
        WS16(head, 36, 0); WS16(head, 38, -200); WS16(head, 40, 1000); WS16(head, 42, 900); WS16(head, 50, 1);

        byte[] hhea = new byte[36];
        W32(hhea, 0, 0x00010000u); WS16(hhea, 4, 850); WS16(hhea, 6, -150); W16(hhea, 34, (ushort)numGlyphs);

        byte[] maxp = new byte[32];
        W32(maxp, 0, 0x00010000u); W16(maxp, 4, (ushort)numGlyphs);

        byte[] hmtx = new byte[numGlyphs * 4];
        for (int i = 0; i < numGlyphs; i++) W16(hmtx, i * 4, widths[i]);

        byte[] os2 = new byte[96];
        W16(os2, 0, 2); W16(os2, 4, 400); WS16(os2, 68, 850); WS16(os2, 70, -150); WS16(os2, 88, 700);

        byte[] post = new byte[32];
        W32(post, 0, 0x00030000u);

        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["OS/2"] = os2,
            ["cmap"] = BuildCustomCmap(mappings),
            ["glyf"] = glyfMs.ToArray(),
            ["head"] = head,
            ["hhea"] = hhea,
            ["hmtx"] = hmtx,
            ["loca"] = loca,
            ["maxp"] = maxp,
            ["name"] = BuildNameTable(postScriptName),
            ["post"] = post
        };

        if (kernPairs is { Length: > 0 })
        {
            int subLen = 14 + kernPairs.Length * 6;
            byte[] kern = new byte[4 + subLen];
            W16(kern, 0, 0); W16(kern, 2, 1);
            W16(kern, 4, 0); W16(kern, 6, (ushort)subLen); W16(kern, 8, 0x0001);
            W16(kern, 10, (ushort)kernPairs.Length);
            for (int i = 0; i < kernPairs.Length; i++)
            {
                int off = 18 + i * 6;
                W16(kern, off, kernPairs[i].Left);
                W16(kern, off + 2, kernPairs[i].Right);
                WS16(kern, off + 4, kernPairs[i].Delta);
            }
            tables["kern"] = kern;
        }

        if (gposPairs is { Length: > 0 })
            tables["GPOS"] = gposPairs;

        return AssembleSfnt(tables);
    }

    private static byte[] BuildCustomCmap((int CodePoint, ushort Gid, ushort AdvanceWidth)[] mappings)
    {
        var sorted = new List<(int Cp, ushort Gid)>(mappings.Length);
        foreach (var m in mappings) sorted.Add((m.CodePoint, m.Gid));
        sorted.Sort((a, b) => a.Cp.CompareTo(b.Cp));

        byte[] fmt12 = new byte[16 + sorted.Count * 12];
        W16(fmt12, 0, 12);
        W32(fmt12, 4, (uint)fmt12.Length);
        W32(fmt12, 12, (uint)sorted.Count);
        for (int i = 0; i < sorted.Count; i++)
        {
            int off = 16 + i * 12;
            W32(fmt12, off, (uint)sorted[i].Cp);
            W32(fmt12, off + 4, (uint)sorted[i].Cp);
            W32(fmt12, off + 8, (uint)sorted[i].Gid);
        }

        byte[] cmap = new byte[12 + fmt12.Length];
        W16(cmap, 2, 1); W16(cmap, 4, 3); W16(cmap, 6, 10); W32(cmap, 8, 12u);
        fmt12.CopyTo(cmap.AsSpan(12));
        return cmap;
    }

    private static byte[] BuildSimpleGlyph(short xMin, short yMin, short xMax, short yMax)
    {
        byte[] g = new byte[16];
        WS16(g, 0, 1); WS16(g, 2, xMin); WS16(g, 4, yMin); WS16(g, 6, xMax); WS16(g, 8, yMax);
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

    private static byte[] AssembleSfnt(SortedDictionary<string, byte[]> tables)
    {
        int headerSize = 12 + tables.Count * 16, total = headerSize;
        foreach (byte[] t in tables.Values) total += (t.Length + 3) & ~3;
        byte[] sfnt = new byte[total];
        W32(sfnt, 0, 0x00010000u); W16(sfnt, 4, (ushort)tables.Count);
        int dirPos = 12, dataPos = headerSize;
        foreach (KeyValuePair<string, byte[]> kv in tables)
        {
            Encoding.ASCII.GetBytes(kv.Key, sfnt.AsSpan(dirPos, 4));
            W32(sfnt, dirPos + 8, (uint)dataPos);
            W32(sfnt, dirPos + 12, (uint)kv.Value.Length);
            kv.Value.CopyTo(sfnt.AsSpan(dataPos));
            dirPos += 16;
            dataPos += (kv.Value.Length + 3) & ~3;
        }
        return sfnt;
    }

    private static void W16(byte[] b, int o, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(o, 2), v);
    private static void WS16(byte[] b, int o, short v) => BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(o, 2), v);
    private static void W32(byte[] b, int o, uint v) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(o, 4), v);

    private static string ReadPageStreamAscii(PdfReaderDocument reader, int page1Based)
    {
        PdfReaderPage page = reader.GetPage(page1Based);
        if (!page.PageDict.TryGet("Contents", out PdfObject? rawContents)) return string.Empty;
        PdfStream? stm = reader.ResolveStream(rawContents);
        return stm is null ? string.Empty : Encoding.Latin1.GetString(reader.GetStreamBytes(stm));
    }
}
