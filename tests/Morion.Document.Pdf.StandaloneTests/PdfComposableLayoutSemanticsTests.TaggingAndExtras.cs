using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Pdf.StandaloneTests;

public sealed partial class PdfComposableLayoutSemanticsTests
{
    /// <summary>
    /// 驗證當文件設定 <c>DefaultTextStyle</c> 時，段落層級明確設定的 <c>FontSize</c> 與 <c>Color</c> 優先於外層預設樣式。
    /// </summary>
    [TestMethod]
    public void Given_CascadedDefaultTextStyleAndExplicitBuilderStyle_When_ResolvingRichText_Then_ExplicitBuilderStyleWins()
    {
        // Arrange
        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(
            PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        var cascaded = new PdfTextSpanBuilder(string.Empty).FontSize(10.0).Color("#333333");
        var rich = new PdfRichTextBuilder();
        rich.FontSize(20.0).Color("#0F6CBD").Span("Headline");

        // Act
        bool singleResolved = PdfLayoutRichTextRenderer.TryResolvePlainSingleLine(
            rich, 400.0, registry, tokenReplacer: null, parentIsRtl: false, cascadedDefault: cascaded,
            out PdfLayoutRichTextRenderer.PlainSingleLineLayout singleLayout);
        List<PdfLayoutRichTextRenderer.WrappedRichLine> wrapped = PdfLayoutRichTextRenderer.WrapRichText(
            rich, 400.0, registry, cascadedDefaultSpan: cascaded);

        // Assert
        Assert.IsTrue(singleResolved);
        Assert.AreEqual(20.0, singleLayout.FontSizePt, 1e-6);
        Assert.AreEqual("0F6CBD", singleLayout.ColorHex);
        Assert.AreEqual(20.0, wrapped[0].Segments[0].Style.FontSizePt, 1e-6);
        Assert.AreEqual("0F6CBD", wrapped[0].Segments[0].Style.ColorHex);
    }

    /// <summary>
    /// 驗證 6pt 小字體跨多行換行時，第 1 行與第 2 行行高完全一致（皆為 <c>6 * 1.32</c>）而非首行過高。
    /// </summary>
    [TestMethod]
    public void Given_SixPointMultiLineSpan_When_WrappingRichText_Then_Line1AndLine2HaveIdenticalLineHeight()
    {
        // Arrange
        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(
            PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        var rich = new PdfRichTextBuilder();
        rich.Span("Small six point footnote text that wraps cleanly across at least two lines.").FontSize(6.0);

        // Act
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines = PdfLayoutRichTextRenderer.WrapRichText(rich, 110.0, registry);

        // Assert
        Assert.IsTrue(lines.Count >= 2);
        Assert.AreEqual(6.0 * 1.32, lines[0].LineHeightPt, 1e-6);
        Assert.AreEqual(lines[0].LineHeightPt, lines[1].LineHeightPt, 1e-6);
    }

    /// <summary>
    /// 驗證 <see cref="PdfLayoutEngine.MeasureNaturalChildWidth"/> 正確穿透語意包裝、<c>VectorCanvas</c>、<c>Lazy</c> 與 <c>DefaultTextStyle</c>。
    /// </summary>
    [TestMethod]
    public void Given_WrappedCanvasLazyAndStyledNodes_When_MeasuringNaturalChildWidth_Then_ReturnsExactNaturalWidths()
    {
        // Arrange
        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(
            PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        var dummyCanvas = new PdfPageCanvas(595.28, 841.89, new PdfMargins(), null, null, isFlowPage: true);
        var ctx = new PdfLayoutEngine.LayoutContext
        {
            Document = new PdfDocumentBuilder(),
            FontRegistry = registry,
            Canvases = [dummyCanvas],
            CurrentCanvas = dummyCanvas,
            PageSize = PdfPageSize.A4Portrait,
            Margins = new PdfMargins(),
            FirstPageHeaderReservePt = 0,
            OtherPageHeaderReservePt = 0,
            FirstPageFooterReservePt = 0,
            OtherPageFooterReservePt = 0
        };

        var semanticCanvas = new PdfLayoutContainer();
        semanticCanvas.SemanticFigure("Diagram").Canvas(180, 40, static _ => { });
        var lazyCanvas = new PdfLayoutContainer();
        lazyCanvas.Lazy(c => c.Canvas(150, 30, static _ => { }));
        var styledText = new PdfLayoutContainer();
        styledText.DefaultTextStyle(s => s.Bold().FontSize(14)).Text("Auto Sized Bold Label");

        // Act
        double wSemantic = PdfLayoutEngine.MeasureNaturalChildWidth(semanticCanvas.BuildNode(), 400.0, ctx);
        double wLazy = PdfLayoutEngine.MeasureNaturalChildWidth(lazyCanvas.BuildNode(), 400.0, ctx);
        double wStyled = PdfLayoutEngine.MeasureNaturalChildWidth(styledText.BuildNode(), 400.0, ctx);

        // Assert
        Assert.AreEqual(180.0, wSemantic, 0.5);
        Assert.AreEqual(150.0, wLazy, 0.5);
        Assert.IsTrue(wStyled > 100.0, $"Expected styled bold text natural width > 100pt, got {wStyled}.");
    }

    /// <summary>
    /// 驗證 PDF/UA 模式下位於 <c>KeepTogether</c> 內的原子表格會正確推入 <c>/Table</c> 結構節點並將表頭標記為 <c>/TH</c>。
    /// </summary>
    [TestMethod]
    public void Given_TaggedPdfWithAtomicLayoutTableInKeepTogether_When_ComposingPdf_Then_EmitsTableAndThStructureElements()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithMetadata(m => m.Title("Atomic Table UA"))
            .WithPdfUaConformance("en-US")
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.KeepTogether(kt => kt.LayoutTable(tbl =>
            {
                tbl.ColumnsDefinition(c => c.RelativeColumn());
                tbl.Header(h => h.Cell().Text("ColHeader"));
                tbl.Cell().Text("ColBody");
            })));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string fullDecoded = Encoding.Latin1.GetString(pdfBytes) + "\n" + ExtractDecodedFlateStreams(pdfBytes);

        // Assert
        StringAssert.Contains(fullDecoded, "/S /Table");
        StringAssert.Contains(fullDecoded, "/S /TH");
        StringAssert.Contains(fullDecoded, "/S /TD");
    }

    /// <summary>
    /// 驗證 PDF/UA 模式下置於 <c>SemanticArtifact</c> 內的背景與邊框仍會輸出 <c>/Artifact</c> 標記而非未標記繪圖路徑。
    /// </summary>
    [TestMethod]
    public void Given_TaggedPdfWithBackgroundAndBorderInsideSemanticArtifact_When_ComposingPdf_Then_MarksBackgroundAndBorderAsArtifacts()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithMetadata(m => m.Title("Artifact Chrome UA"))
            .WithPdfUaConformance("en-US")
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.SemanticArtifact().Background("#EEEEEE").Border(1.0, "#333333").Padding(6).Text("DecorText"));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string streams = ExtractDecodedFlateStreams(pdfBytes);

        // Assert
        StringAssert.Contains(streams, "/Artifact << /Type /Background >> BDC");
        StringAssert.Contains(streams, "/Artifact << /Type /Layout >> BDC");
        StringAssert.Contains(streams, "/Artifact BMC");
    }

    /// <summary>
    /// 驗證 PDF/UA 模式下富文本包含行內元件時，會暫停並重開 <c>/P</c> MCID，不產生巢狀 <c>BDC</c> 或空 <c>BDC\nEMC</c>。
    /// </summary>
    [TestMethod]
    public void Given_TaggedPdfWithRichTextInlineElement_When_ComposingPdf_Then_NeverNestsMcidOrEmitsEmptyMarkedContent()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithMetadata(m => m.Title("Inline Element UA"))
            .WithPdfUaConformance("en-US")
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Text(t =>
            {
                t.Span("Start ");
                t.Element(e => e.Background("#E2E8F0").Padding(2).Text("Chip"));
                t.Span(" End");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        List<string> streams = ExtractDecodedFlateStreamList(pdfBytes);
        int checkedStreams = 0;
        int maxObservedDepth = 0;
        bool hasEmptyMc = false;
        bool anyUnbalanced = false;

        foreach (string s in streams)
        {
            if (!s.Contains("/MCID", StringComparison.Ordinal)) continue;
            checkedStreams++;
            if (s.Contains("BDC\nEMC", StringComparison.Ordinal)) hasEmptyMc = true;
            (int endDepth, int minDepth, int maxDepth) = MeasureMarkedContentDepth(s);
            if (maxDepth > maxObservedDepth) maxObservedDepth = maxDepth;
            if (endDepth != 0 || minDepth < 0) anyUnbalanced = true;
        }

        // Assert
        Assert.IsTrue(checkedStreams >= 1);
        Assert.IsFalse(hasEmptyMc, "Must not emit empty BDC/EMC marked-content scopes.");
        Assert.IsFalse(anyUnbalanced, "All marked-content scopes must be balanced.");
        Assert.AreEqual(1, maxObservedDepth, "Inline elements must suspend/reopen /P MCID instead of nesting BDC inside BDC.");
    }

    /// <summary>
    /// 驗證頁尾使用 <c>SectionLink</c> 與 <c>Dynamic</c> 元件時，能取得真實 <c>TotalPagesHint</c>、查詢章節頁碼並產出內部 GoTo 連結。
    /// </summary>
    [TestMethod]
    public void Given_FooterWithSectionLinkAndDynamicComponent_When_ComposingTwoPagePdf_Then_ResolvesTotalPagesSectionsAndLink()
    {
        // Arrange
        var probe = new FooterProbeDynamicComponent("ch2");
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .WithFooter(f => f.Row(r =>
            {
                r.RelativeItem().SectionLink("ch2").Text("JumpToCh2");
                r.RelativeItem().Dynamic(probe);
            }))
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Page One");
                col.Item().PageBreak();
                col.Item().Section("ch2").Text("Chapter Two");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string fullDecoded = Encoding.Latin1.GetString(pdfBytes) + "\n" + ExtractDecodedFlateStreams(pdfBytes);

        // Assert
        Assert.AreEqual(2, probe.ObservedTotalPagesHint);
        Assert.IsTrue(probe.SectionFound);
        Assert.AreEqual(2, probe.ObservedSectionStartPage);
        StringAssert.Contains(fullDecoded, "/Subtype /Link");
        StringAssert.Contains(fullDecoded, "/S /GoTo /D [");
    }

    /// <summary>
    /// 驗證 <c>BlockDecoration.Before</c> 搭配 <c>SkipOnce</c> 與 <c>Section</c> 時，
    /// 第 2 頁會重測 <c>Before</c> 高度避免與內文重疊，且雙階段能正確探索 <c>Before</c> 內之章節頁碼。
    /// </summary>
    [TestMethod]
    public void Given_BlockDecorationBeforeWithSkipOnceAndSection_When_SpanningTwoPages_Then_ReservesPage2HeightAndResolvesSection()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .Compose(body => body.Column(outer =>
            {
                outer.Item().Text("BeforeSec={SectionStart:ContSec}");
                outer.Item().Decoration(d =>
                {
                    d.Before().SkipOnce().Section("ContSec").Height(36).Background("#FF0000").Text("CONT_HEADER");
                    d.Content().Column(col =>
                    {
                        for (int i = 0; i < 45; i++)
                            col.Item().Height(20).Text($"BODY_ROW_{i:D2}");
                    });
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.IsTrue(reader.PageCount >= 2);
        StringAssert.Contains(page1Text, "BeforeSec=2");
        PdfRenderRect? redHeader = null;
        foreach (PdfRenderRect r in scenes[1].Rectangles)
        {
            if (string.Equals(r.FillColorHex, "#FF0000", StringComparison.OrdinalIgnoreCase))
            {
                redHeader = r;
                break;
            }
        }
        Assert.IsNotNull(redHeader, "Page 2 must render the SkipOnce Before header box.");
        double firstBodyTop = double.MaxValue;
        foreach (PdfRenderTextRun tr in scenes[1].TextRuns)
        {
            if (tr.Text.StartsWith("BODY_ROW_", StringComparison.Ordinal) && tr.TopPt < firstBodyTop)
                firstBodyTop = tr.TopPt;
        }
        Assert.IsTrue(firstBodyTop >= redHeader.TopPt + redHeader.HeightPt - 2.0,
            $"Page 2 body top ({firstBodyTop}) overlapped Before header bottom ({redHeader.TopPt + redHeader.HeightPt}).");
    }

    /// <summary>
    /// 驗證 <c>MultiColumn</c> 內的富文本包含行內元件 <c>Element(...)</c> 時，會正常測量並繪製行內元件內容。
    /// </summary>
    [TestMethod]
    public void Given_MultiColumnWithRichTextInlineElement_When_ComposingPdf_Then_RendersInlineElementText()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.MultiColumn(mc =>
            {
                mc.Columns(2);
                mc.Content().Text(t =>
                {
                    t.Span("Label ");
                    t.Element(e => e.Width(70).Background("#E2E8F0").Text("MC_CHIP"));
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        StringAssert.Contains(extracted, "Label");
        StringAssert.Contains(extracted, "MC_CHIP");
    }

    /// <summary>
    /// 驗證組合表格儲存格 <c>Row(uint.MaxValue)</c> 會因超出安全上限而拋出 <see cref="ArgumentOutOfRangeException"/>，防止整數溢位與 OOM。
    /// </summary>
    [TestMethod]
    public void Given_UIntMaxExplicitRow_When_ConfiguringTableCell_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var table = new PdfComposableTableBuilder();
        PdfComposableTableCellBuilder cell = table.Cell();

        // Act
        Action act = () => cell.Row(uint.MaxValue);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證 <see cref="PdfTextSpanBuilder.Hyperlink"/> 會同步清除既有 <c>SectionLinkName</c>，避免同時輸出外部與內部連結。
    /// </summary>
    [TestMethod]
    public void Given_SpanWithSectionLink_When_SettingHyperlink_Then_ClearsSectionLinkName()
    {
        // Arrange
        var span = new PdfTextSpanBuilder("Click");
        span.SectionLink("sec1");

        // Act
        span.Hyperlink("https://example.com");

        // Assert
        Assert.AreEqual("https://example.com", span.HyperlinkUri);
        Assert.IsNull(span.SectionLinkName);
        Assert.IsNull(span.InternalLinkPage1Based);
    }

    /// <summary>
    /// 驗證對 <see cref="PdfPlaceholders"/> 各方法傳入 <see cref="int.MinValue"/> 時不會拋出 <see cref="OverflowException"/>，並回傳有效字串。
    /// </summary>
    [TestMethod]
    public void Given_IntMinValueIndex_When_CallingPdfPlaceholders_Then_ReturnsValidStringsWithoutOverflow()
    {
        // Arrange
        const int extremeIndex = int.MinValue;

        // Act
        string sentence = PdfPlaceholders.Sentence(extremeIndex);
        string label = PdfPlaceholders.Label(extremeIndex);
        string color = PdfPlaceholders.ColorHex(extremeIndex);

        // Assert
        Assert.IsFalse(string.IsNullOrWhiteSpace(sentence));
        StringAssert.Contains(label, "Placeholder Item ");
        Assert.AreEqual(6, color.Length);
    }
}
