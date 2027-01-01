using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 第一輪 Core 與 PDF 深度稽核之公開 API 與端對端回歸測試，驗證控制字元無窮迴圈、ZipSlip 路徑驗證、
/// 容器串接與 SkipOnce、雙階段 Section 追蹤、Tagged PDF 標記平衡、RTL 表格跨欄、向量畫布堆疊及色碼快取並發安全。
/// </summary>
[TestClass]
public sealed class PdfDocumentPipelineSemanticsTests
{
    /// <summary>
    /// 驗證當文字包含 ASCII DEL (<c>0x7F</c>) 控制字元時，Compose 排版不會陷入無窮迴圈或 OOM，並完整輸出可見文字。
    /// </summary>
    [TestMethod]
    public void Given_TextContainingAsciiDelControlChar_When_ComposingPdf_Then_CompletesAndPreservesVisibleText()
    {
        // Arrange
        const string input = "Alpha\u007FBeta";
        PdfDocumentBuilder builder = MorionPdf.Create()
            .Compose(body => body.Column(col =>
            {
                col.Item().Text(input);
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        Assert.IsTrue(pdfBytes.Length > 100);
        StringAssert.Contains(extracted, "Alpha");
        StringAssert.Contains(extracted, "Beta");
    }

    /// <summary>
    /// 驗證當傳統段落 API 輸入包含 ASCII DEL (<c>0x7F</c>) 控制字元時，繪製管線能安全略過並完整產出 PDF。
    /// </summary>
    [TestMethod]
    public void Given_ParagraphContainingAsciiDelControlChar_When_BuildingPdf_Then_CompletesAndPreservesVisibleText()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .AddParagraph("Gamma\u007FDelta");

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        StringAssert.Contains(extracted, "Gamma");
        StringAssert.Contains(extracted, "Delta");
    }

    /// <summary>
    /// 驗證含尾隨斜線的路徑穿越字串（如 <c>../../etc/</c>）會被 <see cref="OoxmlXmlSecurity.NormalizeAndValidatePartPath"/> 攔截並拋出 <see cref="InvalidDataException"/>。
    /// </summary>
    [TestMethod]
    public void Given_TraversalPathWithTrailingSlash_When_NormalizeAndValidatePartPath_Then_ThrowsInvalidDataException()
    {
        // Arrange
        const string maliciousPath = "../../etc/";

        // Act
        Action act = () => OoxmlXmlSecurity.NormalizeAndValidatePartPath(maliciousPath);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>
    /// 驗證含尾隨斜線的磁碟機前綴路徑（如 <c>C:/evil/</c>）會被 <see cref="OoxmlXmlSecurity.NormalizeAndValidatePartPath"/> 攔截並拋出 <see cref="InvalidDataException"/>。
    /// </summary>
    [TestMethod]
    public void Given_DrivePrefixPathWithTrailingSlash_When_NormalizeAndValidatePartPath_Then_ThrowsInvalidDataException()
    {
        // Arrange
        const string maliciousPath = "C:/evil/";

        // Act
        Action act = () => OoxmlXmlSecurity.NormalizeAndValidatePartPath(maliciousPath);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>
    /// 驗證含反斜線與尾隨反斜線的路徑穿越字串（如 <c>..\secret\</c>）會被攔截並拋出 <see cref="InvalidDataException"/>。
    /// </summary>
    [TestMethod]
    public void Given_BackslashTraversalPathWithTrailingSlash_When_NormalizeAndValidatePartPath_Then_ThrowsInvalidDataException()
    {
        // Arrange
        const string maliciousPath = @"..\secret\";

        // Act
        Action act = () => OoxmlXmlSecurity.NormalizeAndValidatePartPath(maliciousPath);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>
    /// 驗證合法的 OPC 目錄項目路徑（如 <c>word/</c>）經正規化後仍能正常通過並回傳預期路徑。
    /// </summary>
    [TestMethod]
    public void Given_ValidDirectoryPartPath_When_NormalizeAndValidatePartPath_Then_ReturnsNormalizedPath()
    {
        // Arrange
        const string validDirPath = @"\word\";

        // Act
        string normalized = OoxmlXmlSecurity.NormalizeAndValidatePartPath(validDirPath);

        // Assert
        Assert.AreEqual("word/", normalized);
    }

    /// <summary>
    /// 驗證透過 <c>Text("...").SectionLink("Chapter2")</c> 流暢語法建立之跨頁章節連結，會在第 1 頁正確產出可點擊的內部連結註解。
    /// </summary>
    [TestMethod]
    public void Given_SingleSpanTextWithFluentSectionLink_When_ComposingMultiPagePdf_Then_EmitsClickableLinkAnnotation()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Jump to Chapter 2").SectionLink("Chapter2");
                col.Item().PageBreak();
                col.Item().Section("Chapter2").Text("Chapter 2 Destination");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string decodedStreams = ExtractDecodedFlateStreams(pdfBytes);

        // Assert
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(decodedStreams, "/Subtype /Link");
        StringAssert.Contains(decodedStreams, "/S /GoTo /D [");
    }

    /// <summary>
    /// 驗證在啟用 PDF/UA 標籤結構時，裝飾容器內之底線與多行富文本不會產生空的 <c>/P &lt;&lt; /MCID N &gt;&gt; BDC\nEMC</c> 幽靈標籤。
    /// </summary>
    [TestMethod]
    public void Given_TaggedPdfWithUnderlinedAndMultiLineTextInDecoration_When_ComposingPdf_Then_EmitsNoEmptyMarkedContent()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithMetadata(m => m.Title("Tagged Audit Test"))
            .WithPdfUaConformance("en-US")
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Background("#F8FAFC").Padding(8).Text("Underlined Single Line").Underline();
                col.Item().Background("#F8FAFC").Padding(8).Text("Line One\nLine Two");
            }, spacingPt: 6));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        PdfReaderPage page1 = reader.GetPage(1);
        string contentStream = ExtractDecodedFlateStreams(pdfBytes);

        // Assert
        Assert.IsFalse(contentStream.Contains("BDC\nEMC", StringComparison.Ordinal),
            "Content stream must not emit empty BDC/EMC marked-content scopes.");
        StringAssert.Contains(page1.ExtractText(), "Underlined Single Line");
        StringAssert.Contains(page1.ExtractText(), "Line One");
    }

    /// <summary>
    /// 驗證當 <c>Section(...)</c> 位於 <c>Background/Padding</c>、<c>Row</c> 與 <c>LayoutTable</c> 內部時，雙階段排版皆能正確記錄章節頁碼。
    /// </summary>
    [TestMethod]
    public void Given_SectionsInsideDecorationRowAndLayoutTable_When_ComposingTwoPassPdf_Then_ResolvesAllSectionStartPages()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text(t =>
                {
                    t.Span("Decor=");
                    t.BeginPageNumberOfSection("SecDecor");
                    t.Span(" Row=");
                    t.BeginPageNumberOfSection("SecRow");
                    t.Span(" Table=");
                    t.BeginPageNumberOfSection("SecTable");
                });
                col.Item().PageBreak();
                col.Item().Background("#F8FAFC").Padding(6).Section("SecDecor").Text("In Decoration");
                col.Item().Row(r =>
                {
                    r.RelativeItem().Section("SecRow").Text("In Row");
                });
                col.Item().LayoutTable(tbl =>
                {
                    tbl.ColumnsDefinition(c => c.RelativeColumn());
                    tbl.Cell().Element().Section("SecTable").Text("In Table");
                });
            }, spacingPt: 6));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(page1Text, "Decor=2");
        StringAssert.Contains(page1Text, "Row=2");
        StringAssert.Contains(page1Text, "Table=2");
        Assert.IsFalse(page1Text.Contains("{SectionStart:", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 <c>DefaultTextStyle</c> 所設定之刪除線、背景高亮色與字距屬性會正確繼承至子孫富文本並輸出對應 PDF 繪製指令。
    /// </summary>
    [TestMethod]
    public void Given_DefaultTextStyleWithStrikethroughBackgroundAndLetterSpacing_When_ComposingPdf_Then_EmitsCascadedStyleOperators()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body
                .DefaultTextStyle(s => s.Strikethrough().BackgroundColor("#FEF08A").LetterSpacing(0.5))
                .Column(col =>
                {
                    col.Item().Text("Cascaded Styled Text");
                }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string contentStream = ExtractDecodedFlateStreams(pdfBytes);

        // Assert
        StringAssert.Contains(contentStream, "0.5 Tc");
        StringAssert.Contains(contentStream, "0.996 0.941 0.541 rg");
        StringAssert.Contains(contentStream, " l S Q");
        StringAssert.Contains(reader.GetPage(1).ExtractText(), "Cascaded Styled Text");
    }

    /// <summary>
    /// 驗證在相同容器變數上先呼叫 <c>SkipOnce()</c> 再呼叫 <c>Background()</c> 與 <c>Text()</c> 時，不會覆蓋遺失 SkipOnce 包裝。
    /// </summary>
    [TestMethod]
    public void Given_SequentialSkipOnceThenBackgroundOnSameContainer_When_ComposingPdf_Then_PreservesSkipOnce()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Visible Anchor");
                PdfLayoutContainer slot = col.Item();
                slot.SkipOnce();
                slot.Background("#FFF4CE");
                slot.Text("SEQ_SKIP_SENTINEL");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        StringAssert.Contains(extracted, "Visible Anchor");
        Assert.IsFalse(extracted.Contains("SEQ_SKIP_SENTINEL", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證在相同容器變數上先呼叫 <c>Background()</c> 再呼叫 <c>SkipOnce()</c> 與 <c>Text()</c> 時，不會遺失 SkipOnce 包裝且首頁會跳過繪製。
    /// </summary>
    [TestMethod]
    public void Given_SequentialBackgroundThenSkipOnceThenTextOnSameContainer_When_ComposingPdf_Then_PreservesSkipOnce()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Visible Anchor");
                PdfLayoutContainer slot = col.Item();
                slot.Background("#EBF3FC");
                slot.SkipOnce();
                slot.Text("SEQ_BG_SKIP_SENTINEL");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        StringAssert.Contains(extracted, "Visible Anchor");
        Assert.IsFalse(extracted.Contains("SEQ_BG_SKIP_SENTINEL", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證在相同容器變數上連續呼叫三個包裝（<c>Section</c>、<c>DefaultTextStyle</c>、<c>SemanticHeading</c>）再呼叫 <c>Text()</c> 時，全部包裝皆保留生效。
    /// </summary>
    [TestMethod]
    public void Given_ThreeSequentialWrappersOnSameContainer_When_ComposingPdf_Then_PreservesAllWrappers()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithMetadata(m => m.Title("Sequential Wrappers Test"))
            .WithPdfUaConformance("en-US")
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text(t =>
                {
                    t.Span("TargetPage=");
                    t.BeginPageNumberOfSection("ChTwo");
                });
                col.Item().PageBreak();
                PdfLayoutContainer slot = col.Item();
                slot.Section("ChTwo");
                slot.DefaultTextStyle(s => s.Bold().FontSize(14));
                slot.SemanticHeading(2);
                slot.Text("Sequential Heading");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string decodedStreams = ExtractDecodedFlateStreams(pdfBytes);
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string fullText = reader.ExtractAllText();

        // Assert
        StringAssert.Contains(fullText, "TargetPage=2");
        StringAssert.Contains(fullText, "Sequential Heading");
        StringAssert.Contains(decodedStreams, "/S /H2");
    }

    /// <summary>
    /// 驗證在內文使用流暢串接 <c>Background(...).SkipOnce().Text(...)</c> 時，首次出現會確實略過文字繪製。
    /// </summary>
    [TestMethod]
    public void Given_FluentBackgroundThenSkipOnceInBody_When_ComposingPdf_Then_SkipsFirstAppearance()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Primary Visible Body");
                col.Item().Background("#EBF3FC").SkipOnce().Text("DECORATED_SKIP_SENTINEL");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        StringAssert.Contains(extracted, "Primary Visible Body");
        Assert.IsFalse(extracted.Contains("DECORATED_SKIP_SENTINEL", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證在頁首使用 <c>Background(...).SkipOnce().Text(...)</c> 時，第 1 頁會隱藏而第 2 頁會正常顯示。
    /// </summary>
    [TestMethod]
    public void Given_DecoratedSkipOnceInHeader_When_ComposingMultiPagePdf_Then_HiddenOnPage1AndVisibleOnPage2()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(54)
            .WithHeader(hdr => hdr.Background("#EBF3FC").SkipOnce().Text("HDR_PAGE2_ONLY"))
            .Compose(body => body.Column(col =>
            {
                col.Item().Text("Page One Body");
                col.Item().PageBreak();
                col.Item().Text("Page Two Body");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = MorionPdf.Open(pdfBytes);
        string page1Text = reader.GetPage(1).ExtractText();
        string page2Text = reader.GetPage(2).ExtractText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        Assert.IsFalse(page1Text.Contains("HDR_PAGE2_ONLY", StringComparison.Ordinal));
        StringAssert.Contains(page2Text, "HDR_PAGE2_ONLY");
    }

    /// <summary>
    /// 驗證在 RTL 模式下使用 <c>LayoutTable</c> 並設定 <c>ColumnSpan(2)</c> 時，跨欄儲存格座標仍完全落在表格邊界內而不會向右溢出。
    /// </summary>
    [TestMethod]
    public void Given_RtlLayoutTableWithColSpan2_When_ComposingPdf_Then_SpannedCellRemainsWithinTableBounds()
    {
        // Arrange
        const double marginPt = 50.0;
        const double tableWidthPt = 300.0;
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(marginPt)
            .Compose(body => body.ContentFromRightToLeft().Width(tableWidthPt).LayoutTable(tbl =>
            {
                tbl.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(100);
                    cols.ConstantColumn(100);
                    cols.ConstantColumn(100);
                });
                tbl.Cell().ColumnSpan(2).Element().Background("#FF0000").Height(24).Text("SPAN2");
                tbl.Cell().Element().Background("#0000FF").Height(24).Text("SINGLE");
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(pdfBytes);

        // Assert
        Assert.AreEqual(1, scenes.Count);
        PdfRenderRect? redRect = null;
        foreach (PdfRenderRect rect in scenes[0].Rectangles)
        {
            if (string.Equals(rect.FillColorHex, "#FF0000", StringComparison.OrdinalIgnoreCase))
            {
                redRect = rect;
                break;
            }
        }
        Assert.IsNotNull(redRect, "Expected red ColumnSpan(2) rectangle in extracted scene.");
        Assert.IsTrue(redRect.LeftPt >= marginPt - 1.0, $"Red cell LeftPt ({redRect.LeftPt}) must be >= {marginPt}.");
        Assert.IsTrue(redRect.LeftPt + redRect.WidthPt <= marginPt + tableWidthPt + 1.0,
            $"Red cell right edge ({redRect.LeftPt + redRect.WidthPt}) overflowed table right bound ({marginPt + tableWidthPt}).");
        Assert.AreEqual(200.0, redRect.WidthPt, 1.0);
    }

    /// <summary>
    /// 驗證對 <see cref="PdfVectorCanvas"/> 呼叫多餘的 <see cref="PdfVectorCanvas.Restore"/> 時，不會輸出多餘的 PDF <c>Q</c> 指令破壞圖形狀態堆疊。
    /// </summary>
    [TestMethod]
    public void Given_UnmatchedRestoreOnVectorCanvas_When_ComposingPdf_Then_GraphicsStateStackRemainsBalanced()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Canvas(120, 60, static canvas =>
            {
                canvas.Restore().Restore()
                    .FillColor("#0F6CBD")
                    .Rectangle(4, 4, 40, 20)
                    .Fill();
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string stream = ExtractDecodedFlateStreams(pdfBytes);
        int depth = 0;
        int minDepth = 0;
        foreach (string token in stream.Split([' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == "q") depth++;
            else if (token == "Q")
            {
                depth--;
                if (depth < minDepth) minDepth = depth;
            }
        }

        // Assert
        Assert.AreEqual(0, depth, "PDF q/Q graphics state stack must end balanced at depth 0.");
        Assert.AreEqual(0, minDepth, "PDF q/Q graphics state stack must never underflow below 0.");
    }

    /// <summary>
    /// 驗證對 <see cref="PdfVectorCanvas.LineWidth"/> 傳入 <see cref="double.NaN"/> 會拋出 <see cref="ArgumentOutOfRangeException"/>。
    /// </summary>
    [TestMethod]
    public void Given_NaNLineWidthOnVectorCanvas_When_ComposingPdf_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionPdf.Create()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(body => body.Canvas(100, 50, static canvas =>
            {
                canvas.LineWidth(double.NaN);
            }));

        // Act
        Action act = () => builder.ToBytes();

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 驗證多執行緒同時針對共用 <see cref="PdfReaderDocument"/> 執行 <see cref="PdfRasterizationPipeline.ExtractScenes(PdfReaderDocument, IEnumerable{int}?)"/> 時，不會發生字型快取字典競態異常。
    /// </summary>
    [TestMethod]
    public void Given_SharedPdfReaderDocument_When_ExtractingScenesConcurrently_Then_CompletesWithoutException()
    {
        // Arrange
        byte[] pdfBytes = MorionPdf.Create()
            .AddHeading("Concurrent Page 1", 1)
            .AddParagraph("Body text 1")
            .AddPageBreak()
            .AddHeading("Concurrent Page 2", 1)
            .AddParagraph("Body text 2")
            .ToBytes();
        using PdfReaderDocument sharedDoc = MorionPdf.Open(pdfBytes);
        int completedCount = 0;

        // Act
        Parallel.For(0, 16, _ =>
        {
            IReadOnlyList<PdfPageRenderScene> scenes = PdfRasterizationPipeline.ExtractScenes(sharedDoc);
            if (scenes.Count == 2)
                System.Threading.Interlocked.Increment(ref completedCount);
        });

        // Assert
        Assert.AreEqual(16, completedCount);
    }

    /// <summary>
    /// 驗證多執行緒高併發呼叫 <see cref="DocumentColor.NormalizeHex(string, string)"/> 存取 64 槽無鎖快取時，永遠回傳精確色碼且無雜湊碰撞錯讀。
    /// </summary>
    [TestMethod]
    public void Given_ConcurrentThreadsNormalizingVariedHexColors_When_CallingNormalizeHex_Then_ReturnsExactExpectedValues()
    {
        // Arrange
        var inputs = new string[256];
        var expected = new string[256];
        for (int i = 0; i < 256; i++)
        {
            string upper = $"{i:X2}{(255 - i):X2}{(i * 37 & 0xFF):X2}";
            expected[i] = upper;
            inputs[i] = (i & 1) == 0 ? "#" + upper.ToLowerInvariant() : "#" + upper;
        }
        int mismatchCount = 0;

        // Act
        Parallel.For(0, 8, threadIdx =>
        {
            for (int iter = 0; iter < 512; iter++)
            {
                int idx = (threadIdx * 31 + iter) & 255;
                string actual = DocumentColor.NormalizeHex(inputs[idx]);
                if (!string.Equals(actual, expected[idx], StringComparison.Ordinal))
                    System.Threading.Interlocked.Increment(ref mismatchCount);
            }
        });

        // Assert
        Assert.AreEqual(0, mismatchCount);
    }

    /// <summary>
    /// 驗證各式無效十六進位色碼呼叫 <see cref="DocumentColor.TryNormalizeHex"/> 時皆回傳 <see langword="false"/>。
    /// </summary>
    [TestMethod]
    public void Given_InvalidHexColorStrings_When_CallingTryNormalizeHex_Then_ReturnsFalseForAll()
    {
        // Arrange
        string?[] invalidInputs = [null, "", "   ", "#12", "#12345", "#1234567", "#GGGGGG", "123456789"];
        bool anySucceeded = false;

        // Act
        foreach (string? input in invalidInputs)
        {
            if (DocumentColor.TryNormalizeHex(input, out _))
                anySucceeded = true;
        }

        // Assert
        Assert.IsFalse(anySucceeded);
    }

    private static string ExtractDecodedFlateStreams(byte[] pdfBytes)
    {
        ReadOnlySpan<byte> data = pdfBytes;
        ReadOnlySpan<byte> startMarker = "stream"u8;
        ReadOnlySpan<byte> endMarker = "endstream"u8;
        var sb = new StringBuilder();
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
                sb.Append(Encoding.Latin1.GetString(dst.ToArray())).Append('\n');
            }
            catch (InvalidDataException)
            {
                // Skip non-zlib streams such as XMP metadata or uncompressed streams
            }

            pos = bodyStart + endIdx + endMarker.Length;
        }

        return sb.ToString();
    }
}
