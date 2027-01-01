using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Fonts;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 第二輪 PDF 排版引擎深度稽核之回歸測試，完整驗證非有限浮點驗證、容器包裝不遺失子節點、
/// 跨頁動態頁碼重解、雙階段偵測、容器內多欄、固定高度換頁與連續頁防膨脹、跨頁 Row OCG/Decoration 平衡、
/// UAX #9 BiDi 與 RTL ClampLines、DefaultTextStyle 優先權與首行行高、自然寬度計算、PDF/UA 標籤結構、
/// 頁首頁尾 SectionLink/Dynamic、BlockDecoration SkipOnce/DryRun、多欄行內元件、表格座標上限、超連結清除與佔位符防溢位。
/// </summary>
[TestClass]
public sealed partial class PdfComposableLayoutSemanticsTests
{
    /// <summary>
    /// 驗證容器 <c>Padding</c> 傳入 <see cref="double.NaN"/> 時會拋出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [TestMethod]
    public void Given_NaNPadding_When_ConfiguringLayoutContainer_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var container = new PdfLayoutContainer();

        // Act
        Action act = () => container.Padding(double.NaN);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證容器 <c>Width</c> 傳入 <see cref="double.PositiveInfinity"/> 時會拋出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [TestMethod]
    public void Given_PositiveInfinityWidth_When_ConfiguringLayoutContainer_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var container = new PdfLayoutContainer();

        // Act
        Action act = () => container.Width(double.PositiveInfinity);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證容器 <c>Rotate</c> 傳入 <see cref="double.NaN"/> 時會拋出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [TestMethod]
    public void Given_NaNRotateAngle_When_ConfiguringLayoutContainer_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var container = new PdfLayoutContainer();

        // Act
        Action act = () => container.Rotate(double.NaN);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證容器 <c>Translate</c> 傳入 <see cref="double.NegativeInfinity"/> 時會拋出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [TestMethod]
    public void Given_NegativeInfinityTranslate_When_ConfiguringLayoutContainer_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var container = new PdfLayoutContainer();

        // Act
        Action act = () => container.Translate(double.NegativeInfinity, 0.0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證富文本 <c>FontSize</c> 傳入 <see cref="double.PositiveInfinity"/> 時會拋出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [TestMethod]
    public void Given_InfinityFontSize_When_ConfiguringRichTextBuilder_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var rich = new PdfRichTextBuilder();

        // Act
        Action act = () => rich.FontSize(double.PositiveInfinity);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證組合表格 <c>ConstantColumn</c> 傳入 <see cref="double.NaN"/> 時會拋出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [TestMethod]
    public void Given_NaNConstantColumnWidth_When_ConfiguringTableColumns_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var columns = new PdfTableColumnsBuilder();

        // Act
        Action act = () => columns.ConstantColumn(double.NaN);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證在相同容器上先呼叫 <c>Background(...).Text("Hello")</c> 再呼叫 <c>Section("s1")</c> 時，
    /// 不會清空既有文字子節點，且能同時保留文字與章節錨點。
    /// </summary>
    [TestMethod]
    public void Given_BackgroundWithTextThenSectionOnSameContainer_When_ComposingPdf_Then_PreservesTextAndResolvesSection()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("SecPage={SectionStart:s1}");
                col.Item().PageBreak();
                PdfLayoutContainer slot = col.Item();
                slot.Background("#EEEEEE").Text("HelloPreserved");
                slot.Section("s1");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();
        string page2Text = reader.GetPage(2).ExtractText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(page1Text, "SecPage=2");
        StringAssert.Contains(page2Text, "HelloPreserved");
    }

    /// <summary>
    /// 驗證在頁首容器上先呼叫 <c>Background(...).Text(...)</c> 再呼叫 <c>SkipOnce()</c> 時，
    /// 第 1 頁隱藏而第 2 頁完整保留並繪製原文字內容。
    /// </summary>
    [TestMethod]
    public void Given_HeaderBackgroundWithTextThenSkipOnce_When_ComposingTwoPagePdf_Then_PreservesTextOnPage2()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .WithHeader(hdr =>
            {
                hdr.Background("#EBF3FC").Text("HDR_PRESERVED");
                hdr.SkipOnce();
            })
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Body Page 1");
                col.Item().PageBreak();
                col.Item().Text("Body Page 2");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();
        string page2Text = reader.GetPage(2).ExtractText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        Assert.IsFalse(page1Text.Contains("HDR_PRESERVED", StringComparison.Ordinal));
        StringAssert.Contains(page2Text, "HDR_PRESERVED");
    }

    /// <summary>
    /// 驗證多區段富文本（含 <c>CurrentPageNumber()</c>）於第 1 頁底部換頁至第 2 頁時，
    /// 會於換頁後重新解析頁碼並正確輸出 <c>Page 2</c>。
    /// </summary>
    [TestMethod]
    public void Given_MultiSpanCurrentPageNumberBreakingToPage2_When_ComposingPdf_Then_Page2PrintsPage2()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .Compose(body => body.Column(col =>
            {
                col.Item().Height(725).Text("Page 1 Filler");
                col.Item().Text(t =>
                {
                    t.Span("MarkerPage=");
                    t.CurrentPageNumber();
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page2Text = reader.GetPage(2).ExtractText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(page2Text, "MarkerPage=2");
        Assert.IsFalse(page2Text.Contains("MarkerPage=1", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 <c>MultiColumn</c> 內之富文本跨頁至第 2 頁時，會於換頁後重解 <c>{PageNumber}</c> 並在第 2 頁印出 <c>2</c>。
    /// </summary>
    [TestMethod]
    public void Given_MultiColumnRichTextWithPageTokenSpanningTwoPages_When_ComposingPdf_Then_Page2PrintsPage2()
    {
        // Arrange
        var sb = new StringBuilder();
        for (int i = 0; i < 160; i++)
            sb.Append("MC_LINE_").Append(i).Append(" PG={PageNumber}\n");

        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .Compose(body => body.MultiColumn(mc =>
            {
                mc.Columns(2).Spacing(16);
                mc.Content().Text(sb.ToString());
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page2Text = reader.GetPage(2).ExtractText();

        // Assert
        Assert.IsTrue(reader.PageCount >= 2);
        StringAssert.Contains(page2Text, "PG=2");
        Assert.IsFalse(page2Text.Contains("PG=1", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證當全文件僅於 <c>Lazy</c> 節點內包含 <c>{TotalPages}</c> 時，排版引擎會觸發雙階段並於第 1 頁正確輸出總頁數 <c>2</c>。
    /// </summary>
    [TestMethod]
    public void Given_TotalPagesOnlyInsideLazyNode_When_ComposingTwoPagePdf_Then_TriggersTwoPassAndPrintsTotal2()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Lazy(c => c.Text("LazyTotal={TotalPages}"));
                col.Item().PageBreak();
                col.Item().Text("Second Page");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(page1Text, "LazyTotal=2");
    }

    /// <summary>
    /// 驗證當全文件僅於富文本行內元件 <c>Element(...)</c> 內包含 <c>{TotalPages}</c> 時，排版引擎會觸發雙階段並正確輸出總頁數 <c>2</c>。
    /// </summary>
    [TestMethod]
    public void Given_TotalPagesOnlyInsideRichTextInlineElement_When_ComposingTwoPagePdf_Then_TriggersTwoPassAndPrintsTotal2()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text(t =>
                {
                    t.Span("Prefix ");
                    t.Element(e => e.Width(120).Text("InlineTotal={TotalPages}"));
                });
                col.Item().PageBreak();
                col.Item().Text("Second Page");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(page1Text, "InlineTotal=2");
    }

    /// <summary>
    /// 驗證 <c>MultiColumn</c> 置於 <c>Padding</c>/<c>Background</c> 裝飾容器內時，會維持兩欄並排繪製而非退化為單欄溢位。
    /// </summary>
    [TestMethod]
    public void Given_MultiColumnInsidePaddingAndBackground_When_ComposingPdf_Then_RendersTwoSideBySideColumnsWithinBox()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(50)
            .Compose(body => body.Padding(10).Background("#F8FAFC").MultiColumn(mc =>
            {
                mc.Columns(2).Spacing(20);
                mc.Content().Column(col =>
                {
                    col.Item().Height(40).Background("#FF0000").Text("C1A");
                    col.Item().Height(40).Background("#FF0000").Text("C1B");
                    col.Item().Height(40).Background("#0000FF").Text("C2A");
                    col.Item().Height(40).Background("#0000FF").Text("C2B");
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        PdfRenderRect? outerBg = null;
        PdfRenderRect? redRect = null;
        PdfRenderRect? blueRect = null;
        foreach (PdfRenderRect rect in scenes[0].Rectangles)
        {
            if (string.Equals(rect.FillColorHex, "#F8FAFC", StringComparison.OrdinalIgnoreCase)) outerBg = rect;
            else if (string.Equals(rect.FillColorHex, "#FF0000", StringComparison.OrdinalIgnoreCase) && redRect is null) redRect = rect;
            else if (string.Equals(rect.FillColorHex, "#0000FF", StringComparison.OrdinalIgnoreCase) && blueRect is null) blueRect = rect;
        }
        Assert.IsNotNull(outerBg);
        Assert.IsNotNull(redRect);
        Assert.IsNotNull(blueRect);
        Assert.IsTrue(blueRect.LeftPt > redRect.LeftPt + 100.0,
            $"Second column X ({blueRect.LeftPt}) must be positioned to the right of first column X ({redRect.LeftPt}).");
        Assert.IsTrue(outerBg.HeightPt <= 115.0,
            $"Balanced 2-column padded box height ({outerBg.HeightPt}) should be ~100pt, not single-column 180pt.");
    }

    /// <summary>
    /// 驗證設定固定高度 <c>Height(200)</c> 的容器當剩餘頁高不足時會自動換至下一頁，而非溢出頁尾。
    /// </summary>
    [TestMethod]
    public void Given_FixedHeightContainerExceedingRemainingPageSpace_When_ComposingPdf_Then_BreaksToNextPage()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .Compose(body => body.Column(col =>
            {
                col.Item().Height(660).Text("Page 1 Content");
                col.Item().Height(200).Background("#EEEEEE").Text("FixedCardPage2");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();
        string page2Text = reader.GetPage(2).ExtractText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        Assert.IsFalse(page1Text.Contains("FixedCardPage2", StringComparison.Ordinal));
        StringAssert.Contains(page2Text, "FixedCardPage2");
    }

    /// <summary>
    /// 驗證連續單頁模式搭配 <c>ExtendVertical()</c> 與 <c>ExtendLastCellsToTableBottom()</c> 時，
    /// 不會將頁面高度膨脹至十億點上限，而會緊貼自然內容高度。
    /// </summary>
    [TestMethod]
    public void Given_ContinuousPageHeightWithExtendVerticalAndTableExtend_When_ComposingPdf_Then_KeepsCompactNaturalHeight()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithContinuousPageHeight(400.0, maxHeightPt: 10_000.0)
            .WithMargins(24)
            .Compose(body => body.Column(col =>
            {
                col.Item().ExtendVertical().Text("Compact Block");
                col.Item().LayoutTable(tbl =>
                {
                    tbl.ColumnsDefinition(c => c.RelativeColumn());
                    tbl.ExtendLastCellsToTableBottom();
                    tbl.Cell().Text("Row 1");
                });
            }, spacingPt: 8));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        double pageHeight = reader.GetPage(1).HeightPt;

        // Assert
        Assert.AreEqual(1, reader.PageCount);
        Assert.IsTrue(pageHeight < 400.0, $"Continuous page height ({pageHeight}) must stay compact instead of blowing out to maxHeightPt.");
    }

    /// <summary>
    /// 驗證跨頁多欄 <c>Row</c> 包裹於 <c>OptionalLayer</c> 內時，每一頁的 <c>/OC ... BDC</c> 與 <c>EMC</c> 皆嚴格平衡且無巢狀重複。
    /// </summary>
    [TestMethod]
    public void Given_MultiPageRowInsideOptionalLayer_When_ComposingPdf_Then_EveryPageHasBalancedOcgMarkedContent()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .DefineLayer("L1", "Audit Layer")
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .Compose(body => body.OptionalLayer("L1").Row(row =>
            {
                row.RelativeItem().Column(c =>
                {
                    for (int i = 0; i < 45; i++) c.Item().Height(22).Text($"Left {i}");
                });
                row.RelativeItem().Column(c =>
                {
                    for (int i = 0; i < 45; i++) c.Item().Height(22).Text($"Right {i}");
                });
            }, spacingPt: 12));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        List<string> streams = ExtractDecodedFlateStreamList(pdfBytes);
        int ocStreamsChecked = 0;
        int worstMinDepth = 0;
        int worstMaxDepth = 0;
        bool anyUnbalanced = false;

        foreach (string s in streams)
        {
            if (!s.Contains("/OC /OC1 BDC", StringComparison.Ordinal)) continue;
            ocStreamsChecked++;
            (int endDepth, int minDepth, int maxDepth) = MeasureMarkedContentDepth(s);
            if (minDepth < worstMinDepth) worstMinDepth = minDepth;
            if (maxDepth > worstMaxDepth) worstMaxDepth = maxDepth;
            if (endDepth != 0) anyUnbalanced = true;
        }

        // Assert
        Assert.IsTrue(ocStreamsChecked >= 2, "Multi-page row must span at least 2 OCG-marked page streams.");
        Assert.IsFalse(anyUnbalanced, "Every page OCG BDC/EMC stack must end at depth 0.");
        Assert.AreEqual(0, worstMinDepth, "OCG EMC must never underflow below depth 0.");
        Assert.AreEqual(1, worstMaxDepth, "OCG /OC1 BDC must never nest redundantly.");
    }

    /// <summary>
    /// 驗證跨頁多欄 <c>Row</c> 包裹於 <c>Decoration(Before/After)</c> 內時，每頁的 <c>Before</c> 與 <c>After</c> 僅各自繪製一次。
    /// </summary>
    [TestMethod]
    public void Given_MultiPageRowInsideBlockDecoration_When_ComposingPdf_Then_DrawsBeforeAndAfterExactlyOncePerPage()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .Compose(body => body.Decoration(d =>
            {
                d.Before().Text("DEC_BEFORE_MARK");
                d.After().Text("DEC_AFTER_MARK");
                d.Content().Row(row =>
                {
                    row.RelativeItem().Column(c =>
                    {
                        for (int i = 0; i < 45; i++) c.Item().Height(22).Text($"L{i}");
                    });
                    row.RelativeItem().Column(c =>
                    {
                        for (int i = 0; i < 45; i++) c.Item().Height(22).Text($"R{i}");
                    });
                });
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string p1 = reader.GetPage(1).ExtractText();
        string p2 = reader.GetPage(2).ExtractText();

        // Assert
        Assert.IsTrue(reader.PageCount >= 2);
        Assert.AreEqual(1, CountOccurrences(p1, "DEC_BEFORE_MARK"));
        Assert.AreEqual(1, CountOccurrences(p1, "DEC_AFTER_MARK"));
        Assert.AreEqual(1, CountOccurrences(p2, "DEC_BEFORE_MARK"));
        Assert.AreEqual(1, CountOccurrences(p2, "DEC_AFTER_MARK"));
    }

    /// <summary>
    /// 驗證在預設 <c>Auto</c> 方向下，包含希伯來文單字的英文 LTR 句子與多區段文字不會被反轉整句語序。
    /// </summary>
    [TestMethod]
    public void Given_LtrSentenceContainingRtlWordInAutoDirection_When_WrappingRichText_Then_PreservesLtrOrder()
    {
        // Arrange
        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(
            PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        var rich = new PdfRichTextBuilder();
        rich.Span("Hello ");
        rich.Span("שלום").Bold();
        rich.Span(" world");

        // Act
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines = PdfLayoutRichTextRenderer.WrapRichText(rich, 400.0, registry);

        // Assert
        Assert.AreEqual(1, lines.Count);
        Assert.AreEqual(3, lines[0].Segments.Count);
        Assert.AreEqual("Hello ", lines[0].Segments[0].Text);
        Assert.AreEqual("םולש", lines[0].Segments[1].Text);
        Assert.AreEqual(" world", lines[0].Segments[2].Text);
    }

    /// <summary>
    /// 驗證在預設 <c>Auto</c> 方向下，相同樣式區段合併後含希伯來文單字的英文句子維持 LTR 語序且僅反轉希伯來文區段。
    /// </summary>
    [TestMethod]
    public void Given_SameStyleLtrSentenceContainingRtlWordInAutoDirection_When_WrappingRichText_Then_CoalescesAndPreservesLtrOrder()
    {
        // Arrange
        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(
            PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        var rich = new PdfRichTextBuilder();
        rich.Span("Hello ");
        rich.Span("שלום");
        rich.Span(" world");

        // Act
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines = PdfLayoutRichTextRenderer.WrapRichText(rich, 400.0, registry);

        // Assert
        Assert.AreEqual(1, lines.Count);
        Assert.AreEqual(1, lines[0].Segments.Count);
        Assert.AreEqual("Hello םולש world", lines[0].Segments[0].Text);
    }

    /// <summary>
    /// 驗證 RTL 多區段段落啟用 <c>ClampLines</c> 時，省略號會附加於邏輯尾端（視覺最左側）且不超出可用寬度。
    /// </summary>
    [TestMethod]
    public void Given_RtlMultiSpanParagraphWithClampLines_When_WrappingRichText_Then_AppendsEllipsisAtLogicalEndWithinLimit()
    {
        // Arrange
        PdfFontFamilyRegistry registry = PdfFontFamilyRegistry.Create(
            PdfEmbeddedFontManager.Create(explicitFontBytes: null, autoDiscoverSystemFont: false));
        var rich = new PdfRichTextBuilder();
        rich.ContentFromRightToLeft().ClampLines(1, "...");
        rich.Span("שלום ").Bold();
        rich.Span("עולם רחב מאוד להדגמת חיתוך שורה ארוכה במיוחד");

        // Act
        List<PdfLayoutRichTextRenderer.WrappedRichLine> lines = PdfLayoutRichTextRenderer.WrapRichText(rich, 110.0, registry);

        // Assert
        Assert.AreEqual(1, lines.Count);
        Assert.IsTrue(lines[0].Segments.Count >= 2);
        StringAssert.Contains(lines[0].Segments[0].Text, "...");
        Assert.IsFalse(lines[0].Segments[^1].Text.Contains("...", StringComparison.Ordinal),
            "Ellipsis must be on logical-last (visual-leftmost) segment, not logical-first (visual-rightmost) segment.");
        Assert.IsTrue(lines[0].TotalWidthPt <= 110.1,
            $"Clamped RTL line width ({lines[0].TotalWidthPt}) must stay within maxWidthPt.");
    }

    private sealed class FooterProbeDynamicComponent(string sectionName) : IPdfDynamicComponent
    {
        public int ObservedTotalPagesHint { get; private set; }
        public bool SectionFound { get; private set; }
        public int ObservedSectionStartPage { get; private set; }

        public PdfDynamicComposeResult Compose(PdfDynamicContext context)
        {
            ObservedTotalPagesHint = context.TotalPagesHint;
            if (context.TryGetSectionPages(sectionName, out PdfSectionPageRange range))
            {
                SectionFound = true;
                ObservedSectionStartPage = range.StartPageNumber;
            }

            PdfLayoutContainer c = context.CreateContainer();
            c.Text($"P{context.PageNumber}/{context.TotalPagesHint}");
            return new PdfDynamicComposeResult { Content = c };
        }
    }

    private static (int EndDepth, int MinDepth, int MaxDepth) MeasureMarkedContentDepth(string stream)
    {
        int depth = 0;
        int minDepth = 0;
        int maxDepth = 0;
        foreach (string token in stream.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token is "BDC" or "BMC")
            {
                depth++;
                if (depth > maxDepth) maxDepth = depth;
            }
            else if (token == "EMC")
            {
                depth--;
                if (depth < minDepth) minDepth = depth;
            }
        }
        return (depth, minDepth, maxDepth);
    }

    private static int CountOccurrences(string text, string needle)
    {
        int count = 0;
        int pos = 0;
        while ((pos = text.IndexOf(needle, pos, StringComparison.Ordinal)) >= 0)
        {
            count++;
            pos += needle.Length;
        }
        return count;
    }

    private static string ExtractDecodedFlateStreams(byte[] pdfBytes) =>
        string.Join("\n", ExtractDecodedFlateStreamList(pdfBytes));

    private static List<string> ExtractDecodedFlateStreamList(byte[] pdfBytes)
    {
        ReadOnlySpan<byte> data = pdfBytes;
        ReadOnlySpan<byte> startMarker = "stream"u8;
        ReadOnlySpan<byte> endMarker = "endstream"u8;
        var list = new List<string>();
        int pos = 0;

        while (pos < data.Length)
        {
            int idx = data[pos..].IndexOf(startMarker);
            if (idx < 0) break;
            int bodyStart = pos + idx + startMarker.Length;
            if (bodyStart < data.Length && data[bodyStart] == (byte)'\r') bodyStart++;
            if (bodyStart < data.Length && data[bodyStart] == (byte)'\n') bodyStart++;

            int endIdx = data[bodyStart..].IndexOf(endMarker);
            if (endIdx < 0) break;
            int bodyLen = endIdx;
            while (bodyLen > 0 && data[bodyStart + bodyLen - 1] is (byte)'\r' or (byte)'\n')
                bodyLen--;

            try
            {
                using var src = new MemoryStream(pdfBytes, bodyStart, bodyLen, writable: false);
                using var zlib = new ZLibStream(src, CompressionMode.Decompress);
                using var dst = new MemoryStream();
                zlib.CopyTo(dst);
                list.Add(Encoding.Latin1.GetString(dst.ToArray()));
            }
            catch (InvalidDataException)
            {
                // Skip non-zlib streams such as XMP metadata or uncompressed streams
            }

            pos = bodyStart + endIdx + endMarker.Length;
        }

        return list;
    }
}
