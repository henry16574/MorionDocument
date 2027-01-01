using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Ocr;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 第二輪 PDF Canvas、SVG、AcroForm、版面擷取、OCR 與結構樹稽核回歸測試，
/// 覆蓋 Cycle 2B 全部 14 項確認缺陷（含無窮迴圈、SVG Pattern 堆疊溢位、窄長條圖崩潰、RTL 對齊、
/// VectorCanvas 透明度覆寫、SVG 漸層與文字遺失、AcroForm 扁平化損毀、SVG XML/旋轉錨點、
/// Form XObject 資源與局部 ExtGState、代理對切割與直排 RichRuns、NaN 繞過、多樣式定位富文字、
/// 結構樹過期頁碼與 SVG 負半徑圓弧/文字錨點/DEL 寬度）。
/// </summary>
[TestClass]
public sealed class PdfCanvasRenderingSemanticsTests
{
    private static readonly double[] SingleBarValue = [10.0];
    private static readonly int[] TwoPageObjIds = [10, 20];

    /// <summary>
    /// 驗證具頁首之 Compose PDF 包含高度超過可用內文區的 FlowTable 列時，不會陷入無窮分頁迴圈或 OOM，且能正常產出 PDF。
    /// </summary>
    [TestMethod]
    public void Given_ComposedDocumentWithHeaderAndOversizedFlowTableRow_When_ToBytes_Then_CompletesWithoutInfiniteLoop()
    {
        // Arrange
        var tallCellSb = new StringBuilder(1200);
        for (int i = 0; i < 60; i++)
        {
            if (i > 0) tallCellSb.Append(' ');
            tallCellSb.Append("OversizedRowContent");
        }
        string tallCellText = tallCellSb.ToString();
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .WithPageSize(new PdfPageSize(260.0, 220.0))
            .WithMargins(24.0)
            .WithHeader(h => h.Text("Header Reserve Line"))
            .Compose(body => body.Column(col =>
            {
                col.Item().FlowTable(tbl =>
                {
                    tbl.AddHeaderRow("ColA");
                    tbl.AddRow(tallCellText);
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        Assert.IsTrue(doc.PageCount is >= 1 and <= 10);
        StringAssert.Contains(MorionPdf.ExtractText(pdfBytes), "OversizedRowContent");
    }

    /// <summary>
    /// 驗證 SVG 包含自我遞迴參照的 pattern 時，渲染器會偵測循環並安全中止，不致拋出無法攔截的 StackOverflowException。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithSelfReferencingPattern_When_RenderSvg_Then_AbortsCycleCleanlyWithoutStackOverflow()
    {
        // Arrange
        const string cyclicSvg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"100\">" +
            "<defs><pattern id=\"p\" width=\"10\" height=\"10\" patternUnits=\"userSpaceOnUse\">" +
            "<rect width=\"10\" height=\"10\" fill=\"url(#p)\"/></pattern></defs>" +
            "<rect width=\"100\" height=\"100\" fill=\"url(#p)\"/></svg>";
        var stream = new StringBuilder();

        // Act
        PdfSvgVectorRenderer.RenderSvg(stream, 200.0, 0.0, 0.0, 100.0, 100.0, cyclicSvg);
        string ops = stream.ToString();

        // Assert
        Assert.IsTrue(ops.Length > 0);
        StringAssert.Contains(ops, "W n");
    }

    /// <summary>
    /// 驗證 SVG 包含互相循環參照的 pattern 之後，finally 正確清除活動集合，使後續正常 pattern 仍可正確填色渲染。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithMutualPatternCycleFollowedByValidPattern_When_RenderSvg_Then_AbortsCycleAndRendersValidPattern()
    {
        // Arrange
        const string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"100\">" +
            "<defs>" +
            "<pattern id=\"pa\" width=\"20\" height=\"20\" patternUnits=\"userSpaceOnUse\"><rect width=\"20\" height=\"20\" fill=\"url(#pb)\"/></pattern>" +
            "<pattern id=\"pb\" width=\"20\" height=\"20\" patternUnits=\"userSpaceOnUse\"><rect width=\"20\" height=\"20\" fill=\"url(#pa)\"/></pattern>" +
            "<pattern id=\"ok\" width=\"20\" height=\"20\" patternUnits=\"userSpaceOnUse\"><rect width=\"10\" height=\"10\" fill=\"#FF0000\"/></pattern>" +
            "</defs>" +
            "<rect x=\"0\" y=\"0\" width=\"40\" height=\"40\" fill=\"url(#pa)\"/>" +
            "<rect x=\"50\" y=\"0\" width=\"40\" height=\"40\" fill=\"url(#ok)\"/>" +
            "</svg>";
        var stream = new StringBuilder();

        // Act
        PdfSvgVectorRenderer.RenderSvg(stream, 200.0, 0.0, 0.0, 100.0, 100.0, svg);
        string ops = stream.ToString();

        // Assert
        StringAssert.Contains(ops, "1 0 0 rg");
    }

    /// <summary>
    /// 驗證寬度小於 147pt 的窄版水平長條圖不會因 Math.Clamp 最小邊界大於最大邊界而拋出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_NarrowHorizontalBarChartBelowMinGutterThreshold_When_ToBytes_Then_RendersWithoutArgumentException()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .UseObjectStreams(false)
            .WithAutoSystemFontEmbedding(false)
            .AddChart(
                c => c.Type(ChartType.Bar).Categories("A").AddSeries("S", SingleBarValue),
                widthPt: 120.0,
                heightPt: 100.0);

        // Act
        byte[] pdfBytes = builder.ToBytes();

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        Assert.AreEqual(1, doc.PageCount);
        Assert.IsFalse(Encoding.Latin1.GetString(pdfBytes).Contains("NaN", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證水平由右至左（RTL）文件使用 AddParagraph(string) 時，不應強設明確靠左對齊，而應自動套用靠右對齊。
    /// </summary>
    [TestMethod]
    public void Given_RtlDocumentWithAddParagraphString_When_Rendered_Then_ParagraphAlignsRight()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(50.0)
            .WithWritingDirection(PdfWritingDirection.HorizontalRightToLeft)
            .AddParagraph("RtlAutoRight");

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));

        // Assert
        PdfLayoutTextRun? run = FindRunContaining(layout, "RtlAutoRight");
        Assert.IsNotNull(run);
        Assert.IsTrue(run.LeftPt > layout.WidthPt * 0.5, $"Expected right-aligned LeftPt > {layout.WidthPt * 0.5}, got {run.LeftPt}.");
    }

    /// <summary>
    /// 驗證水平由右至左（RTL）文件明確傳入 TextAlignment.Left 時，仍尊重明確靠左對齊設定（反面/對照驗證）。
    /// </summary>
    [TestMethod]
    public void Given_RtlDocumentWithExplicitLeftAlignedParagraph_When_Rendered_Then_ExplicitLeftAlignmentIsPreserved()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(50.0)
            .WithWritingDirection(PdfWritingDirection.HorizontalRightToLeft)
            .AddParagraph("ExplicitLeft", alignment: TextAlignment.Left);

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));

        // Assert
        PdfLayoutTextRun? run = FindRunContaining(layout, "ExplicitLeft");
        Assert.IsNotNull(run);
        Assert.IsTrue(run.LeftPt < 100.0, $"Expected left-aligned LeftPt < 100, got {run.LeftPt}.");
    }

    /// <summary>
    /// 驗證 PdfVectorCanvas 在填色透明度與描邊透明度不同時呼叫 FillAndStroke，應拆分為獨立的填色與描邊通道以保留兩者透明度。
    /// </summary>
    [TestMethod]
    public void Given_VectorCanvasWithDistinctFillAndStrokeOpacity_When_FillAndStroke_Then_EmitsSeparatePassesPreservingBothOpacities()
    {
        // Arrange
        var canvas = new PdfVectorCanvas(0.0, 0.0, 120.0, 80.0, 200.0, alpha => alpha < 0.5 ? "/GS1" : "/GS2", null);

        // Act
        canvas.FillColor("#0078D4", 0.2)
              .StrokeColor("#0078D4", 1.0)
              .Rectangle(0.0, 0.0, 50.0, 50.0)
              .FillAndStroke();
        string ops = canvas.FinalizeStream();

        // Assert
        StringAssert.Contains(ops, "/GS1 gs");
        StringAssert.Contains(ops, "\nf\nQ\n");
        StringAssert.Contains(ops, "/GS0 gs");
        StringAssert.Contains(ops, "\nS\nQ\n");
        Assert.IsFalse(ops.Contains("\nB\n", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 PdfVectorCanvas 在填色透明度與描邊透明度相等時呼叫 FillAndStroke，仍輸出精簡的單一 B 運算子（正面驗證）。
    /// </summary>
    [TestMethod]
    public void Given_VectorCanvasWithEqualFillAndStrokeOpacity_When_FillAndStroke_Then_EmitsCombinedFillStrokeOperator()
    {
        // Arrange
        var canvas = new PdfVectorCanvas(0.0, 0.0, 120.0, 80.0, 200.0, _ => "/GS2", null);

        // Act
        canvas.FillColor("#0078D4", 1.0)
              .StrokeColor("#0078D4", 1.0)
              .Rectangle(0.0, 0.0, 50.0, 50.0)
              .FillAndStroke();
        string ops = canvas.FinalizeStream();

        // Assert
        StringAssert.Contains(ops, "\nB\n");
    }

    /// <summary>
    /// 驗證透過 PdfCanvasRenderer.AddImage 嵌入含 linearGradient 與 text 元素的 SVG 時，應正確輸出 PDF Shading 物件並保留文字。
    /// </summary>
    [TestMethod]
    public void Given_SvgWithLinearGradientAndTextAddedToFlowDocument_When_ToBytes_Then_EmitsShadingAndText()
    {
        // Arrange
        const string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"160\" height=\"60\" viewBox=\"0 0 160 60\">" +
            "<defs><linearGradient id=\"grad1\" x1=\"0%\" y1=\"0%\" x2=\"100%\" y2=\"0%\">" +
            "<stop offset=\"0%\" stop-color=\"#FF0000\"/><stop offset=\"100%\" stop-color=\"#0000FF\"/>" +
            "</linearGradient></defs>" +
            "<rect x=\"0\" y=\"0\" width=\"160\" height=\"60\" fill=\"url(#grad1)\"/>" +
            "<text x=\"12\" y=\"36\" font-size=\"14\" fill=\"#000000\">SvgFlowText</text>" +
            "</svg>";
        byte[] svgBytes = Encoding.UTF8.GetBytes(svg);

        // Act
        byte[] pdfBytes = MorionPdf.Create()
            .UseObjectStreams(false)
            .WithAutoSystemFontEmbedding(false)
            .AddImage(svgBytes, maxWidthPt: 200.0, maxHeightPt: 80.0)
            .ToBytes();

        // Assert
        StringAssert.Contains(Encoding.Latin1.GetString(pdfBytes), "/ShadingType 2");
        StringAssert.Contains(MorionPdf.ExtractText(pdfBytes), "SvgFlowText");
    }

    /// <summary>
    /// 驗證 AcroForm 扁平化同時保留繼承自 /Pages 的 /Resources、展開間接 /Contents 陣列，且不將微小實數（如 2048-UPM FontMatrix）截斷歸零。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithInheritedResourcesIndirectContentsArrayAndSmallFontMatrix_When_Flattened_Then_PreservesResourcesContentsAndRealPrecision()
    {
        // Arrange
        const string baseStreamText = "BT /F1 12 Tf 72 720 Td (BasePageText) Tj ET";
        byte[] rawPdf = BuildMinimalPdf(
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [ 7 0 R ] >> >>",
            "<< /Type /Pages /Kids [ 3 0 R ] /Count 1 /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> >>",
            "<< /Type /Page /Parent 2 0 R /Contents 5 0 R /Annots [ 7 0 R ] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding /FontMatrix [ 0.00048828125 0 0 0.00048828125 0 0 ] >>",
            "[ 6 0 R ]",
            string.Create(CultureInfo.InvariantCulture, $"<< /Length {Encoding.Latin1.GetByteCount(baseStreamText)} >>\nstream\n{baseStreamText}\nendstream"),
            "<< /Type /Annot /Subtype /Widget /FT /Tx /T (Customer) /Rect [ 72 650 220 672 ] /P 3 0 R /DA (/Helv 12 Tf 0 g) >>"
        ]);
        var values = new Dictionary<string, string?> { ["Customer"] = "Alice" };
        var opts = new PdfFormFillOptions(flatten: true, autoDiscoverSystemFont: false);

        // Act
        byte[] flattened = PdfAcroFormFiller.Fill(rawPdf, values, opts);

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(flattened);
        PdfReaderPage page = doc.GetPage(1);
        Assert.IsTrue(page.EffectiveResources.TryGet("Font", out _), "Inherited /Font resources must be preserved after flattening.");
        Assert.IsTrue(page.EffectiveResources.TryGet("XObject", out _), "Flattened /XObject appearance must be registered.");
        Assert.IsTrue(page.PageDict.TryGet("Contents", out PdfObject? rawContents));
        PdfArray? contentsArr = doc.ResolveArray(rawContents);
        Assert.IsNotNull(contentsArr);
        foreach (PdfObject entry in contentsArr.Items)
        {
            Assert.IsInstanceOfType<PdfIndirectRef>(entry);
            PdfObject? resolvedEntry = doc.ResolveObject(((PdfIndirectRef)entry).ObjectNumber);
            Assert.IsInstanceOfType<PdfStream>(resolvedEntry, "Every /Contents entry must resolve directly to a stream, never a nested PdfArray.");
        }

        PdfDict? fontDict = doc.ResolveObject(4) as PdfDict;
        Assert.IsNotNull(fontDict);
        PdfArray? fontMatrix = fontDict.GetArray("FontMatrix");
        Assert.IsNotNull(fontMatrix);
        Assert.IsInstanceOfType<PdfNumber>(fontMatrix[0]);
        Assert.AreEqual(0.00048828125, ((PdfNumber)fontMatrix[0]).Value, 1e-10);

        string extracted = page.ExtractText();
        StringAssert.Contains(extracted, "BasePageText");
        StringAssert.Contains(extracted, "Alice");
    }

    /// <summary>
    /// 驗證 PdfSvgPageExporter 輸出包含無效 XML 控制字元的文字段時，會先清除控制字元以產出可被 XDocument.Parse 合法解析的 SVG。
    /// </summary>
    [TestMethod]
    public void Given_PageLayoutRunContainingInvalidXmlControlChars_When_BuildPageSvg_Then_ProducesValidParseableXml()
    {
        // Arrange
        var run = new PdfLayoutTextRun(
            Text: "Hello\u0000\u000BWorld\u001F",
            LeftPt: 10.0,
            TopPt: 20.0,
            RightPt: 80.0,
            BottomPt: 34.0,
            BaselineTopDownPt: 32.0,
            FontSizePt: 12.0,
            IsBold: false,
            IsItalic: false,
            IsMonospace: false,
            ColorHex: "111827",
            FontName: "Helvetica",
            Opacity: 1.0,
            RotationDegrees: 0.0,
            DrawOrder: 1);
        var layout = new PdfPageLayout(
            PageNumber: 1,
            WidthPt: 200.0,
            HeightPt: 100.0,
            BackgroundColorHex: "FFFFFF",
            BackgroundGradientEndHex: null,
            BackgroundGradientAngle: 0.0,
            BackgroundImage: null,
            TextRuns: [run],
            Lines: [],
            Rectangles: [],
            Rules: [],
            Images: []);

        // Act
        string svg = PdfSvgPageExporter.BuildPageSvg(layout);
        XDocument parsed = XDocument.Parse(svg);

        // Assert
        Assert.IsNotNull(parsed.Root);
        StringAssert.Contains(svg, "HelloWorld");
    }

    /// <summary>
    /// 驗證 /Rotate 90 頁面中視覺水平的文字經擷取後，顯示空間旋轉角為 0 度且輸出 SVG 不會額外旋轉 90 度。
    /// </summary>
    [TestMethod]
    public void Given_PdfPageWithRotate90AndVisualHorizontalText_When_ExtractedAndExportedToSvg_Then_DisplayRotationIsZero()
    {
        // Arrange
        const string streamText = "BT /F1 12 Tf 0 1 -1 0 100 100 Tm (RotatedPageText) Tj ET";
        byte[] pdfBytes = BuildMinimalPdf(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Rotate 90 /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            string.Create(CultureInfo.InvariantCulture, $"<< /Length {Encoding.Latin1.GetByteCount(streamText)} >>\nstream\n{streamText}\nendstream")
        ]);

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));
        string svg = PdfSvgPageExporter.BuildPageSvg(layout);

        // Assert
        PdfLayoutTextRun? run = FindRunContaining(layout, "RotatedPageText");
        Assert.IsNotNull(run);
        Assert.AreEqual(0.0, run.RotationDegrees, 0.05);
        Assert.IsFalse(svg.Contains("transform=\"rotate(", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 180 度倒置旋轉文字於 SVG 匯出時，以文字原點 OriginXPt 而非外接框左緣 LeftPt 作為 text x 與 rotate 軸心。
    /// </summary>
    [TestMethod]
    public void Given_PdfPageWith180DegreeRotatedText_When_ExtractedAndExportedToSvg_Then_AnchorUsesOriginXPt()
    {
        // Arrange
        const string streamText = "BT /F1 12 Tf -1 0 0 -1 300 500 Tm (UpsideDown) Tj ET";
        byte[] pdfBytes = BuildMinimalPdf(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            string.Create(CultureInfo.InvariantCulture, $"<< /Length {Encoding.Latin1.GetByteCount(streamText)} >>\nstream\n{streamText}\nendstream")
        ]);

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));
        string svg = PdfSvgPageExporter.BuildPageSvg(layout);

        // Assert
        PdfLayoutTextRun? run = FindRunContaining(layout, "UpsideDown");
        Assert.IsNotNull(run);
        Assert.IsTrue(run.OriginXPt.HasValue);
        Assert.AreEqual(300.0, run.OriginXPt.Value, 0.1);
        Assert.IsTrue(run.LeftPt < 290.0);
        StringAssert.Contains(svg, "<text x=\"300\"");
        StringAssert.Contains(svg, " 300 292)\"");
    }

    /// <summary>
    /// 驗證透過 Overlay 套用半透明 Form XObject 圖層後，PdfPageLayoutExtractor 能繼承外層圖形狀態透明度而非重置為 1.0。
    /// </summary>
    [TestMethod]
    public void Given_OverlayLayerWithOpacityAppliedToPdf_When_ExtractedByLayoutExtractor_Then_FormXObjectInheritsOpacity()
    {
        // Arrange
        byte[] basePdf = MorionPdf.Create().WithAutoSystemFontEmbedding(false).AddParagraph("BaseBody").ToBytes();
        byte[] layerPdf = MorionPdf.Create().WithAutoSystemFontEmbedding(false).AddParagraph("LayerOpacityCheck").ToBytes();
        byte[] combined = MorionPdf.Overlay(basePdf, layerPdf, new PdfPageLayerOptions { Opacity = 0.25 });

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(combined);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));

        // Assert
        PdfLayoutTextRun? run = FindRunContaining(layout, "LayerOpacityCheck");
        Assert.IsNotNull(run);
        Assert.AreEqual(0.25, run.Opacity, 0.02);
    }

    /// <summary>
    /// 驗證局部 ExtGState 僅設定 /CA（描邊透明度）而省略 /ca（填色透明度）時，不會將既有填色透明度覆寫回 1.0；
    /// 且省略 /Resources 的 Form XObject 會繼承外層頁面的字型資源。
    /// </summary>
    [TestMethod]
    public void Given_PartialExtGStateAndFormXObjectWithoutResources_When_Extracted_Then_PreservesFillAlphaAndInheritsResources()
    {
        // Arrange
        const string pageStream = "/GSFill gs /GSStrokeOnly gs /Fm1 Do";
        const string formStream = "BT /F1 12 Tf 40 700 Td (InheritedFormAndAlpha) Tj ET";
        byte[] pdfBytes = BuildMinimalPdf(
        [
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 612 792 ] /Resources << /Font << /F1 4 0 R >> /ExtGState << /GSFill << /ca 0.3 >> /GSStrokeOnly << /CA 0.5 >> >> /XObject << /Fm1 6 0 R >> >> /Contents 5 0 R >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            string.Create(CultureInfo.InvariantCulture, $"<< /Length {Encoding.Latin1.GetByteCount(pageStream)} >>\nstream\n{pageStream}\nendstream"),
            string.Create(CultureInfo.InvariantCulture, $"<< /Type /XObject /Subtype /Form /BBox [ 0 0 612 792 ] /Length {Encoding.Latin1.GetByteCount(formStream)} >>\nstream\n{formStream}\nendstream")
        ]);

        // Act
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));

        // Assert
        PdfLayoutTextRun? run = FindRunContaining(layout, "InheritedFormAndAlpha");
        Assert.IsNotNull(run);
        Assert.AreEqual(0.3, run.Opacity, 0.01);
    }

    /// <summary>
    /// 驗證窄欄富文字段落包含 UTF-16 代理對字元（如 Emoji 與 CJK 擴展 B）時，斷行絕不會將單一代理對切割為孤立高低代理碼元。
    /// </summary>
    [TestMethod]
    public void Given_NarrowRichParagraphWithSurrogatePairs_When_ToBytes_Then_NeverSplitsSurrogatePairAcrossOperators()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .UseObjectStreams(false)
            .WithAutoSystemFontEmbedding(false)
            .WithPageSize(new PdfPageSize(90.0, 200.0))
            .WithMargins(10.0)
            .AddParagraph(p => p.AddRichRun("A\U0001F600\U00020000B", 14.0, isBold: false, isItalic: false, isMonospace: false, colorHex: "000000"));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, doc.GetPage(1));

        // Assert
        Assert.IsTrue(layout.TextRuns.Count > 0);
        foreach (PdfLayoutTextRun run in layout.TextRuns)
        {
            for (int i = 0; i < run.Text.Length; i++)
            {
                if (char.IsHighSurrogate(run.Text[i]))
                {
                    Assert.IsTrue(i + 1 < run.Text.Length && char.IsLowSurrogate(run.Text[i + 1]), "Found split high surrogate.");
                    i++;
                }
                else
                {
                    Assert.IsFalse(char.IsLowSurrogate(run.Text[i]), "Found orphaned low surrogate.");
                }
            }
        }
    }

    /// <summary>
    /// 驗證直排模式（VerticalRightToLeft）中以 AddRichRun 建立且 Content 為空的段落會完整繪製 RichRuns 文字且不切割代理對。
    /// </summary>
    [TestMethod]
    public void Given_VerticalDocumentWithRichRunParagraphAndSurrogatePair_When_ToBytes_Then_RendersRichRunsIntact()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .UseObjectStreams(false)
            .WithAutoSystemFontEmbedding(false)
            .WithWritingDirection(PdfWritingDirection.VerticalRightToLeft)
            .AddParagraph(p =>
            {
                p.AddRichRun("縱排", 12.0, isBold: false, isItalic: false, isMonospace: false, colorHex: "000000");
                p.AddRichRun("\U00020000測試", 12.0, isBold: false, isItalic: false, isMonospace: false, colorHex: "000000");
            });

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        StringAssert.Contains(extracted, "縱");
        StringAssert.Contains(extracted, "排");
        StringAssert.Contains(extracted, "\U00020000");
        StringAssert.Contains(extracted, "測");
        StringAssert.Contains(extracted, "試");
    }

    /// <summary>
    /// 驗證 OCR 設定之 MinimumConfidence 為 double.NaN 時，MakeSearchableAsync 會立即拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    public async Task Given_OcrOptionsWithNaNMinimumConfidence_When_MakeSearchableAsync_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] pdfBytes = MorionPdf.Create().AddSpacer(10.0).ToBytes();
        var engine = new StubOcrEngine([]);
        var options = new PdfOcrSearchableOptions { MinimumConfidence = double.NaN };

        // Act
        Func<Task> act = async () => await MorionPdf.MakeSearchableAsync(pdfBytes, engine, options);

        // Assert
        await Assert.ThrowsExceptionAsync<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 OCR 辨識字詞包含 NaN 座標時，寫入器會安全略過無效字詞且絕不向 PDF 串流輸出 NaN，並保留合法字詞。
    /// </summary>
    [TestMethod]
    public async Task Given_OcrWordsWithNaNCoordinatesAndValidWord_When_MakeSearchableAsync_Then_SkipsInvalidWordAndNeverEmitsNaN()
    {
        // Arrange
        byte[] pdfBytes = MorionPdf.Create().UseObjectStreams(false).AddSpacer(10.0).ToBytes();
        var engine = new StubOcrEngine(
        [
            new PdfOcrWord("CorruptedWord", double.NaN, 0.2, 0.1, 0.05, Confidence: 0.95),
            new PdfOcrWord("CleanOcrToken", 0.1, 0.2, 0.2, 0.05, Confidence: 0.95)
        ]);
        var options = new PdfOcrSearchableOptions
        {
            SkipPagesWithExistingText = false,
            UseIncrementalUpdate = false
        };

        // Act
        byte[] searchable = await MorionPdf.MakeSearchableAsync(pdfBytes, engine, options);
        string extracted = MorionPdf.ExtractText(searchable);

        // Assert
        StringAssert.Contains(extracted, "CleanOcrToken");
        Assert.IsFalse(extracted.Contains("CorruptedWord", StringComparison.Ordinal));
        Assert.IsFalse(Encoding.Latin1.GetString(searchable).Contains("NaN", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證漸層色標偏移量包含 double.NaN 時，BuildLinearGradientShadingDict 會安全歸一化而不向 /Bounds 輸出 NaN。
    /// </summary>
    [TestMethod]
    public void Given_GradientStopsContainingNaNOffset_When_BuildLinearGradientShadingDict_Then_NeverEmitsNaNInBounds()
    {
        // Arrange
        (double Offset, string Hex)[] stops =
        [
            (0.0, "FF0000"),
            (double.NaN, "00FF00"),
            (1.0, "0000FF")
        ];

        // Act
        string shadingDict = PdfWriterEngine.BuildLinearGradientShadingDict(0.0, 0.0, 100.0, 0.0, stops);

        // Assert
        Assert.IsFalse(shadingDict.Contains("NaN", StringComparison.Ordinal));
        StringAssert.Contains(shadingDict, "/FunctionType 3");
        StringAssert.Contains(shadingDict, "/Bounds [");
    }

    /// <summary>
    /// 驗證 RenderPositionedRichText 在同一行內混合粗體紅字與標準黑字時，能逐段保留各自字型與顏色樣式。
    /// </summary>
    [TestMethod]
    public void Given_PositionedRichTextWithMixedStyleRunsOnSingleLine_When_Rendered_Then_PreservesEachRunStyleInline()
    {
        // Arrange
        var para = new PdfRichParagraph(
            Runs:
            [
                new PdfRichRun("Bold: ", 12.0, Bold: true, ColorHex: "FF0000"),
                new PdfRichRun("Normal", 12.0, Bold: false, ColorHex: "000000")
            ],
            Alignment: TextAlignment.Left,
            BulletChar: null,
            BulletColorHex: null,
            SpaceAfterPt: 0.0,
            LineSpacingMultiple: 1.2,
            HangingIndentPt: 0.0);
        var item = new PdfPositionedRichTextItem(
            XPt: 20.0, YPt: 20.0, WidthPt: 300.0, HeightPt: 100.0,
            Paragraphs: [para],
            VerticalAlignment: VerticalAlignment.Top,
            PadLeftPt: 4.0, PadRightPt: 4.0, PadTopPt: 4.0, PadBottomPt: 4.0,
            FontScale: 1.0);
        var sb = new StringBuilder();

        // Act
        PdfWriterEngine.RenderPositionedRichText(sb, pageH: 400.0, item);
        string ops = sb.ToString();

        // Assert
        StringAssert.Contains(ops, "1 0 0 rg");
        StringAssert.Contains(ops, "/F2 12 Tf (Bold: ) Tj");
        StringAssert.Contains(ops, "0 0 0 rg");
        StringAssert.Contains(ops, "/F1 12 Tf (Normal) Tj");
    }

    /// <summary>
    /// 驗證 RenderPositionedRichText 當多行出現相同文字但樣式不同時，第二行不會因 IndexOf 誤配而套用第一行樣式。
    /// </summary>
    [TestMethod]
    public void Given_PositionedRichTextWithRepeatedTextAcrossDifferentStyledRuns_When_Rendered_Then_SecondLineKeepsItsOwnStyle()
    {
        // Arrange
        var para = new PdfRichParagraph(
            Runs:
            [
                new PdfRichRun("Same\n", 12.0, Bold: true, ColorHex: "FF0000"),
                new PdfRichRun("Same", 12.0, Bold: false, ColorHex: "0000FF")
            ],
            Alignment: TextAlignment.Left,
            BulletChar: null,
            BulletColorHex: null,
            SpaceAfterPt: 0.0,
            LineSpacingMultiple: 1.2,
            HangingIndentPt: 0.0);
        var item = new PdfPositionedRichTextItem(
            XPt: 20.0, YPt: 20.0, WidthPt: 300.0, HeightPt: 100.0,
            Paragraphs: [para],
            VerticalAlignment: VerticalAlignment.Top,
            PadLeftPt: 4.0, PadRightPt: 4.0, PadTopPt: 4.0, PadBottomPt: 4.0,
            FontScale: 1.0);
        var sb = new StringBuilder();

        // Act
        PdfWriterEngine.RenderPositionedRichText(sb, pageH: 400.0, item);
        string ops = sb.ToString();

        // Assert
        StringAssert.Contains(ops, "1 0 0 rg");
        StringAssert.Contains(ops, "/F2 12 Tf (Same) Tj");
        StringAssert.Contains(ops, "0 0 1 rg");
        StringAssert.Contains(ops, "/F1 12 Tf (Same) Tj");
    }

    /// <summary>
    /// 驗證 PdfStructureTreeBuilder 在第 0 頁推入葉節點但於第 1 頁綁定 MCID 時，會更新 /Pg 指向第 1 頁物件並傳遞語言標記。
    /// </summary>
    [TestMethod]
    public void Given_PushedLeafElementOnPage0BoundToMcidOnPage1_When_EmitObjects_Then_UpdatesPageRefAndPropagatesLanguage()
    {
        // Arrange
        var tree = new PdfStructureTreeBuilder();
        var stream = new StringBuilder();
        tree.PushElement("P", pageIndex: 0);
        tree.BeginLeafMcid(stream, pageIndex: 1, "P", language: "zh-TW");
        PdfStructureTreeBuilder.EndMarkedContent(stream);
        tree.PopElement();
        var objects = new SortedDictionary<int, byte[]>();
        int nextId = 50;

        // Act
        int? rootId = tree.EmitObjects(TwoPageObjIds, objects, ref nextId);

        // Assert
        Assert.IsTrue(rootId.HasValue);
        string? pObj = null;
        foreach (byte[] raw in objects.Values)
        {
            string s = Encoding.ASCII.GetString(raw);
            if (s.Contains("/S /P", StringComparison.Ordinal))
            {
                pObj = s;
                break;
            }
        }
        Assert.IsNotNull(pObj);
        StringAssert.Contains(pObj, "/Pg 20 0 R");
        StringAssert.Contains(pObj, "/Lang (zh-TW)");
    }

    /// <summary>
    /// 驗證 SVG 橢圓弧命令包含負半徑（如 A -20 -20 ...）時，依據 W3C SVG 1.1 F.6.2 取絕對值並輸出三次貝茲曲線而非直線。
    /// </summary>
    [TestMethod]
    public void Given_SvgPathWithNegativeArcRadii_When_RenderSvg_Then_EmitsCubicArcCurvesNotStraightLine()
    {
        // Arrange
        const string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\">" +
            "<path d=\"M 0 0 A -20 -20 0 0 1 40 0\" stroke=\"#000000\" fill=\"none\"/>" +
            "</svg>";
        var sb = new StringBuilder();

        // Act
        PdfSvgVectorRenderer.RenderSvg(sb, 200.0, 0.0, 0.0, 100.0, 100.0, svg);
        string ops = sb.ToString();

        // Assert
        StringAssert.Contains(ops, " c ");
        Assert.IsFalse(ops.Contains("40 0 l ", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 SVG text 元素含 text-anchor="end" 與多行 tspan 時，不附加尾端多餘間距且每行各自依行寬計算對齊偏移。
    /// </summary>
    [TestMethod]
    public void Given_SvgTextWithEndAnchorAndMultiLineTspans_When_RenderSvg_Then_AlignsEachLineIndependentlyWithoutTrailingGap()
    {
        // Arrange
        PdfFontFamilyRegistry fontRegistry = PdfFontFamilyRegistry.Create(PdfEmbeddedFontManager.Create(null, false));
        const string svg =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 200 100\">" +
            "<text x=\"100\" y=\"30\" font-size=\"12\" text-anchor=\"end\" fill=\"#000000\">" +
            "<tspan x=\"100\" y=\"30\">LongFirstLine</tspan>" +
            "<tspan x=\"100\" y=\"50\">Hi</tspan>" +
            "</text></svg>";
        double w1 = fontRegistry.MeasureStyledTextWidthPt("LongFirstLine", 12.0, null, false, false, false);
        double w2 = fontRegistry.MeasureStyledTextWidthPt("Hi", 12.0, null, false, false, false);
        var sb = new StringBuilder();

        // Act
        PdfSvgVectorRenderer.RenderSvg(sb, 200.0, 0.0, 0.0, 200.0, 100.0, svg, fontRegistry: fontRegistry);
        List<double> xCoords = ExtractSvgTextTmXCoords(sb.ToString());

        // Assert
        Assert.AreEqual(2, xCoords.Count);
        Assert.AreEqual(100.0 - w1, xCoords[0], 0.15);
        Assert.AreEqual(100.0 - w2, xCoords[1], 0.15);
    }

    /// <summary>
    /// 驗證 ASCII DEL（0x7F）控制字元在 MeasureCharWidth 中回傳 0 寬度，與文字繪製管線略過行為一致。
    /// </summary>
    [TestMethod]
    public void Given_AsciiDelControlChar_When_MeasureCharWidth_Then_ReturnsZero()
    {
        // Arrange
        const char delChar = '\x7F';

        // Act
        double width = PdfWriterEngine.MeasureCharWidth(delChar, 12.0, PdfFontFamily.Sans);

        // Assert
        Assert.AreEqual(0.0, width);
    }

    private static List<double> ExtractSvgTextTmXCoords(string ops)
    {
        const string marker = "BT 1 0 0 -1 ";
        var coords = new List<double>();
        int pos = 0;
        while ((pos = ops.IndexOf(marker, pos, StringComparison.Ordinal)) >= 0)
        {
            int xStart = pos + marker.Length;
            int xEnd = ops.IndexOf(' ', xStart);
            if (xEnd <= xStart) break;
            if (double.TryParse(ops.AsSpan(xStart, xEnd - xStart), NumberStyles.Float, CultureInfo.InvariantCulture, out double x))
                coords.Add(x);
            pos = xEnd;
        }
        return coords;
    }

    private static PdfLayoutTextRun? FindRunContaining(PdfPageLayout layout, string needle)
    {
        foreach (PdfLayoutTextRun run in layout.TextRuns)
        {
            if (run.Text.Contains(needle, StringComparison.Ordinal))
                return run;
        }
        return null;
    }

    private static byte[] BuildMinimalPdf(IReadOnlyList<string> objectBodies, int rootObjNum = 1)
    {
        using var ms = new MemoryStream();
        static void WriteAscii(MemoryStream target, string s)
        {
            byte[] b = Encoding.Latin1.GetBytes(s);
            target.Write(b, 0, b.Length);
        }

        WriteAscii(ms, "%PDF-1.7\n");
        var offsets = new long[objectBodies.Count + 1];
        for (int i = 0; i < objectBodies.Count; i++)
        {
            offsets[i + 1] = ms.Position;
            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objectBodies[i]}\nendobj\n"));
        }

        long xrefOffset = ms.Position;
        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"xref\n0 {objectBodies.Count + 1}\n0000000000 65535 f \n"));
        for (int i = 1; i <= objectBodies.Count; i++)
            WriteAscii(ms, string.Create(CultureInfo.InvariantCulture, $"{offsets[i]:D10} 00000 n \n"));

        WriteAscii(ms, string.Create(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objectBodies.Count + 1} /Root {rootObjNum} 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n"));
        return ms.ToArray();
    }

    private sealed class StubOcrEngine(IReadOnlyList<PdfOcrWord> words) : IPdfOcrEngine
    {
        public Task<PdfOcrPageResult> RecognizePageAsync(PdfOcrPageInput pageInput, CancellationToken ct = default) =>
            Task.FromResult(new PdfOcrPageResult(pageInput.PageNumber, words));
    }
}
