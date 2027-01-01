using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Xfa;

namespace Morion.Document.Pdf.StandaloneTests;

public sealed partial class PdfSecurityAndReaderSemanticsTests
{
    /// <summary>
    /// 驗證當內容串流連續出現 25,000 個孤立右括號 <c>)</c> 時，
    /// 迭代化後之 <see cref="PdfTokenizer.ReadNextContentToken"/> 不會拋出 <see cref="StackOverflowException"/> 並安全結束（#224 #13）。
    /// </summary>
    [TestMethod]
    public void Given_25000StrayClosingParens_When_ReadNextContentToken_Then_ReturnsFalseWithoutStackOverflow()
    {
        // Arrange
        byte[] malformed = new byte[25_000];
        Array.Fill(malformed, (byte)')');
        var tok1 = new PdfTokenizer(malformed);
        var tok2 = new PdfTokenizer(malformed);

        // Act
        bool hasToken1 = tok1.ReadNextContentToken(out _, out _);
        bool hasToken2 = tok2.ReadNextContentTokenWithSpan(out _, out _, out _, out _);

        // Assert
        Assert.IsFalse(hasToken1);
        Assert.IsFalse(hasToken2);
    }

    /// <summary>
    /// 驗證惡意建構之 <c>/ObjStm</c> 宣告 <c>/N 1000000000 /First 0</c> 時，
    /// <see cref="PdfXrefParser.ResolveObject"/> 不會因未設限容量而配置數 GB 記憶體或引發 <see cref="OutOfMemoryException"/>（#224 #14）。
    /// </summary>
    [TestMethod]
    public void Given_CraftedObjStmWithBillionNAndZeroFirst_When_ResolveObject_Then_ReturnsNullWithoutOom()
    {
        // Arrange
        byte[] pdf = BuildPdfWithCraftedObjStm();
        var parser = new PdfXrefParser(pdf);

        // Act
        PdfObject? resolved = parser.ResolveObject(10);

        // Assert
        Assert.IsNull(resolved);
    }

    /// <summary>
    /// 驗證阿拉伯-印度數字（<c>١٢٣</c>）與波斯數字（<c>۱۲۳</c>）在 RTL 段落內重排時維持由左至右順序（#224 #17）。
    /// </summary>
    [TestMethod]
    public void Given_RtlLineWithArabicIndicAndPersianDigits_When_ReorderVisualLine_Then_PreservesDigitsLeftToRight()
    {
        // Arrange
        const string arabicDigitsLine = "مرحبا \u0661\u0662\u0663";
        const string persianDigitsLine = "سلام \u06F1\u06F2\u06F3";

        // Act
        string reorderedArabic = PdfBiDiAndShapingEngine.ReorderVisualLine(arabicDigitsLine, PdfTextDirection.RightToLeft);
        string reorderedPersian = PdfBiDiAndShapingEngine.ReorderVisualLine(persianDigitsLine, PdfTextDirection.RightToLeft);

        // Assert
        StringAssert.Contains(reorderedArabic, "\u0661\u0662\u0663");
        StringAssert.Contains(reorderedPersian, "\u06F1\u06F2\u06F3");
    }

    /// <summary>
    /// 驗證 RTL 行內嵌含組合附加符號之拉丁字母（<c>e\u0301</c>）時，組合符號依 UAX #9 W1 繼承基底字元方向並緊隨其後（#224 #17）。
    /// </summary>
    [TestMethod]
    public void Given_RtlLineWithLatinCombiningMark_When_ReorderVisualLine_Then_KeepsMarkAttachedToBaseLetter()
    {
        // Arrange
        const string logical = "مرحبا cafe\u0301";

        // Act
        string visual = PdfBiDiAndShapingEngine.ReorderVisualLine(logical, PdfTextDirection.RightToLeft);

        // Assert
        StringAssert.Contains(visual, "cafe\u0301");
    }

    /// <summary>
    /// 驗證透過 <see cref="PdfEmbeddedFontManager.RegisterDirectGlyph"/> 註冊連字或替換字形（如 <c>fi</c>）後，
    /// 再以 <see cref="PdfEmbeddedFontManager.RegisterCodePoint"/> 註冊基準字元 <c>'f'</c> 時不得被連字字形覆寫（#224 #18）。
    /// </summary>
    [TestMethod]
    public void Given_LigatureRegisteredViaRegisterDirectGlyph_When_RegisterCodePointForBaseChar_Then_DoesNotReturnLigatureGid()
    {
        // Arrange
        PdfEmbeddedFontManager manager = PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: true);
        if (!manager.HasEmbeddedFont || manager.Font is null)
        {
            Assert.Inconclusive("System TrueType font not available on host.");
            return;
        }
        ushort baseFGid = manager.Font.GetGlyphId('f');
        ushort substitutedGid = (ushort)(baseFGid == 1 ? 2 : 1);
        ushort ligatureSubsetGid = manager.RegisterDirectGlyph(substitutedGid, 'f', ['i']);

        // Act
        ushort realFSubsetGid = manager.RegisterCodePoint('f');

        // Assert
        Assert.AreNotEqual(ligatureSubsetGid, realFSubsetGid);
    }

    /// <summary>
    /// 驗證子簽章欄位透過 <c>/Parent</c> 繼承 <c>/FT /Sig</c> 且簽章字典省略選用 <c>/Type /Sig</c> 時，
    /// <see cref="PdfSignaturePipeline.ReadAllSignatureEntries"/> 仍能正確偵測（#224 #40）。
    /// </summary>
    [TestMethod]
    public void Given_InheritedFtSigWithOmittedSigType_When_ReadAllSignatureEntries_Then_DetectsSignature()
    {
        // Arrange
        byte[] pdf = BuildClassicXrefPdf(new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [ 4 0 R ] >> >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] >>"),
            [4] = Encoding.ASCII.GetBytes("<< /FT /Sig /T (ParentSig) /Kids [ 5 0 R ] >>"),
            [5] = Encoding.ASCII.GetBytes("<< /Type /Annot /Subtype /Widget /Parent 4 0 R /V 6 0 R /Rect [ 0 0 0 0 ] >>"),
            [6] = Encoding.ASCII.GetBytes("<< /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange [ 0 10 20 10 ] /Contents <30820001> >>")
        }, rootId: 1, out _);

        // Act
        IReadOnlyList<PdfSignaturePipeline.PdfParsedSignatureEntry> entries = PdfSignaturePipeline.ReadAllSignatureEntries(pdf);

        // Assert
        Assert.AreEqual(1, entries.Count);
        Assert.AreEqual("ParentSig", entries[0].FieldName);
    }

    /// <summary>
    /// 驗證當 <c>/Catalog /AcroForm</c> 為內嵌字典且含 <c>/DR</c> 與 <c>/DA</c> 時，
    /// 簽署升級為間接物件過程必須完整保留既有條目（#224 #40）。
    /// </summary>
    [TestMethod]
    public void Given_InlineAcroFormWithDrAndDa_When_PrepareAndSign_Then_PreservesDrAndDa()
    {
        // Arrange
        byte[] pdf = BuildClassicXrefPdf(new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R /AcroForm << /DR << /Font << /Helv 4 0 R >> >> /DA (/Helv 10 Tf 0 g) /Fields [] >> >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] >>"),
            [4] = Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>")
        }, rootId: 1, out _);
        var opts = new PdfDigitalSignatureOptions { FieldName = "SignInline", SignatureReserveBytes = 128 };

        // Act
        byte[] signed = PdfSignaturePipeline.PrepareAndSign(pdf, opts, static _ => [0x30, 0x03, 0x02, 0x01, 0x01]);
        using PdfReaderDocument reopened = PdfReaderDocument.Open(signed);
        PdfDict? acroForm = reopened.Catalog is not null && reopened.Catalog.TryGet("AcroForm", out PdfObject? af)
            ? reopened.ResolveDict(af)
            : null;

        // Assert
        Assert.IsNotNull(acroForm);
        Assert.IsTrue(acroForm.ContainsKey("DR"));
        Assert.IsTrue(acroForm.ContainsKey("DA"));
    }

    /// <summary>
    /// 驗證 <see cref="MorionPdf.StampImage"/> 處理具 <c>/Outlines</c>（含 <c>/Parent</c>）及間接 <c>/Contents</c> 陣列之 PDF 時，
    /// 能正確展開內容陣列並保留大綱節點之 <c>/Parent</c> 參考（#224 #41）。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithOutlinesParentAndIndirectContentsArray_When_StampImage_Then_PreservesOutlineParentAndStamps()
    {
        // Arrange
        byte[] content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 72 720 Td (Original) Tj ET");
        byte[] pdf = BuildClassicXrefPdf(new SortedDictionary<int, byte[]>
        {
            [1] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R /Outlines 7 0 R >>"),
            [2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>"),
            [3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>"),
            [4] = Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
            [5] = Encoding.ASCII.GetBytes("[ 6 0 R ]"),
            [6] = PdfWriterEngine.BuildStreamObject(string.Create(CultureInfo.InvariantCulture, $"<< /Length {content.Length} >>"), content),
            [7] = Encoding.ASCII.GetBytes("<< /Type /Outlines /First 8 0 R /Last 8 0 R /Count 1 >>"),
            [8] = Encoding.ASCII.GetBytes("<< /Title (Chapter 1) /Parent 7 0 R /Dest [ 3 0 R /Fit ] >>")
        }, rootId: 1, out _);

        // Act
        byte[] stamped = MorionPdf.StampImage(pdf, Minimal1x1Jpeg, page1Based: 1, xPt: 50, yPt: 50, maxWidthPt: 20, maxHeightPt: 20);
        using PdfReaderDocument reopened = PdfReaderDocument.Open(stamped);
        PdfDict? outlines = reopened.Catalog is not null && reopened.Catalog.TryGet("Outlines", out PdfObject? o)
            ? reopened.ResolveDict(o)
            : null;
        PdfDict? firstItem = outlines is not null && outlines.TryGet("First", out PdfObject? f)
            ? reopened.ResolveDict(f)
            : null;

        // Assert
        Assert.IsNotNull(firstItem);
        Assert.IsTrue(firstItem.ContainsKey("Parent"));
        StringAssert.Contains(reopened.ExtractAllText(), "Original");
    }

    /// <summary>
    /// 驗證 Apple AAT <c>kern</c> v1 子表宣告超大 <c>uint</c> 長度（<c>0xFFFFFFF0</c>）時，
    /// <see cref="TrueTypeKerningParser.ParseKerningPairs"/> 使用 64 位元運算不會發生整數溢位或切片例外（#224 #44）。
    /// </summary>
    [TestMethod]
    public void Given_AppleAatKernV1WithHugeSubtableLength_When_ParseKerningPairs_Then_ReturnsSafelyWithoutOverflow()
    {
        // Arrange
        byte[] kernTable = new byte[24];
        BinaryPrimitives.WriteUInt16BigEndian(kernTable.AsSpan(0, 2), 1); // version 1.0 (upper 16 bits)
        BinaryPrimitives.WriteUInt32BigEndian(kernTable.AsSpan(4, 4), 1); // nTables = 1
        BinaryPrimitives.WriteUInt32BigEndian(kernTable.AsSpan(8, 4), 0xFFFFFFF0u); // overflowing length
        BinaryPrimitives.WriteUInt16BigEndian(kernTable.AsSpan(12, 2), 0); // coverage: horizontal format 0
        var tables = new Dictionary<string, TrueTypeTableRecord>(StringComparer.Ordinal)
        {
            ["kern"] = new(0x6B65726Eu, 0u, 0u, (uint)kernTable.Length)
        };

        // Act
        Dictionary<uint, short> pairs = TrueTypeKerningParser.ParseKerningPairs(kernTable, tables);

        // Assert
        Assert.IsNotNull(pairs);
    }

    /// <summary>
    /// 驗證 <see cref="PdfMathVectorRenderer.Measure"/> 與 <see cref="PdfMathVectorRenderer.AppendEquationInRect"/>
    /// 接收 <c>NaN</c> 或 <c>Infinity</c> 參數時僅輸出有限數值且不產生無效 PDF 運算子（#224 #45）。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteFontSizeOrRect_When_MeasuringAndRenderingMath_Then_ProducesFiniteOutputWithoutNaN()
    {
        // Arrange
        MathNode expr = new MathTokenNode("x", MathTokenKind.Identifier);
        var fontRegistry = PdfFontFamilyRegistry.Create(PdfEmbeddedFontManager.CreateEmpty());
        var sb = new StringBuilder();

        // Act
        (double w, double asc, double desc) = PdfMathVectorRenderer.Measure(expr, double.NaN, fontRegistry);
        PdfMathVectorRenderer.AppendEquationInRect(
            sb, expr, boxX: double.NaN, boxY: 10, boxW: 100, boxH: 40,
            fontSizePt: double.PositiveInfinity, colorHex: "#000000",
            alignment: TextAlignment.Center, equationNumber: "(1)", fontRegistry: fontRegistry);
        PdfMathVectorRenderer.AppendEquationInRect(
            sb, expr, boxX: 10, boxY: 10, boxW: 100, boxH: 40,
            fontSizePt: double.NaN, colorHex: "#000000",
            alignment: TextAlignment.Center, equationNumber: null, fontRegistry: fontRegistry);

        // Assert
        Assert.IsTrue(double.IsFinite(w) && double.IsFinite(asc) && double.IsFinite(desc));
        Assert.IsFalse(sb.ToString().Contains("NaN", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(sb.ToString().Contains("Infinity", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// 驗證 XFA <c>datasets</c> 含多個同葉名稱欄位（<c>Billing.City</c> 與 <c>Shipping.City</c>）時，
    /// 以限定路徑填充 <c>Shipping.City</c> 不得誤改 <c>Billing.City</c>（#224 #46）。
    /// </summary>
    [TestMethod]
    public void Given_XfaWithDuplicateLeafNames_When_FillDatasetsWithQualifiedPath_Then_UpdatesOnlyTargetSubform()
    {
        // Arrange
        const string xfaXml =
            "<xdp:xdp xmlns:xdp='http://ns.adobe.com/xdp/'>" +
            "<xfa:datasets xmlns:xfa='http://www.xfa.org/schema/xfa-data/1.0/'><xfa:data><Form>" +
            "<Billing><City>OldBilling</City></Billing>" +
            "<Shipping><City>OldShipping</City></Shipping>" +
            "</Form></xfa:data></xfa:datasets></xdp:xdp>";
        byte[] pdf = BuildMinimalXfaPdf(xfaXml);

        // Act
        byte[] updated = PdfXfaProcessor.FillDatasets(pdf, new Dictionary<string, string>
        {
            ["Form.Shipping.City"] = "Tokyo"
        });
        PdfXfaDocumentInfo info = PdfXfaProcessor.Inspect(updated);

        // Assert
        string datasetsXml = info.Packets[0].XmlContent;
        StringAssert.Contains(datasetsXml, "<Billing><City>OldBilling</City></Billing>");
        StringAssert.Contains(datasetsXml, "<Shipping><City>Tokyo</City></Shipping>");
    }

    /// <summary>
    /// 驗證 XFA 範本包含極端溢位座標（<c>x="700pt"</c>、<c>y="1e8pt"</c>）與 <c>NaN</c> 長度時，
    /// <see cref="PdfXfaProcessor.FlattenToStaticPdf"/> 能安全鉗制並產出有限頁數之有效 PDF（#224 #46）。
    /// </summary>
    [TestMethod]
    public void Given_XfaWithExtremeCoordinatesAndNaNLength_When_FlattenToStaticPdf_Then_CompletesWithBoundedPages()
    {
        // Arrange
        const string xfaXml =
            "<xdp:xdp xmlns:xdp='http://ns.adobe.com/xdp/'>" +
            "<template xmlns='http://www.xfa.org/schema/xfa-template/3.3/'>" +
            "<subform name='Form'>" +
            "<field name='NearEdge' x='700pt' y='10pt' w='NaNpt' h='20pt'><value><text>EdgeVal</text></value></field>" +
            "<field name='HugeY' x='10pt' y='1e8pt' w='100pt' h='20pt'><value><text>FarVal</text></value></field>" +
            "</subform></template></xdp:xdp>";
        byte[] pdf = BuildMinimalXfaPdf(xfaXml);

        // Act
        byte[] flattened = PdfXfaProcessor.FlattenToStaticPdf(pdf);
        using PdfReaderDocument reopened = PdfReaderDocument.Open(flattened);

        // Assert
        Assert.IsTrue(reopened.PageCount is >= 1 and <= 500);
    }

    /// <summary>
    /// 驗證 <see cref="PdfTokenizer.ReadObject"/> 遇到溢位浮點數（<c>1e500</c>）時不得產出非有限之 <see cref="PdfNumber"/>（#224 #53）。
    /// </summary>
    [TestMethod]
    public void Given_OverflowingExponentToken_When_ReadObject_Then_RejectsNonFiniteNumber()
    {
        // Arrange
        var tokenizer = new PdfTokenizer(Encoding.ASCII.GetBytes("1e500"));

        // Act
        PdfObject? obj = tokenizer.ReadObject();

        // Assert
        Assert.IsFalse(obj is PdfNumber n && !double.IsFinite(n.Value));
    }

    /// <summary>
    /// 驗證 <see cref="MorionPdf.StampImage"/> 傳入 <c>NaN</c> 座標時應拋出 <see cref="ArgumentOutOfRangeException"/>（#224 #53）。
    /// </summary>
    [TestMethod]
    public void Given_NaNCoordinate_When_StampImage_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] pdf = MorionPdf.Create().AddParagraph("Stamp guard").ToBytes();

        // Act
        Action act = () => MorionPdf.StampImage(
            pdf, Minimal1x1Jpeg, page1Based: 1,
            xPt: double.NaN, yPt: 10, maxWidthPt: 50, maxHeightPt: 50);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }
}
