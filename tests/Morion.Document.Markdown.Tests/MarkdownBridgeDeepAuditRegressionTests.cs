using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;
using Morion.Document.Markdown.Core.Syntax;
using Morion.Document.Markdown.Forward;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Pdf;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 針對 <c>Morion.Document.Markdown</c> 雙向橋接層深度稽核發現之公式驗證、工作表命名、GFM 連結管線、SVG 健全性、格式化輔助、來源偵測與 PDF 排序缺陷之回歸單元測試。
/// </summary>
[TestClass]
public sealed class MarkdownBridgeDeepAuditRegressionTests
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "MarkdownBridgeDeepAuditRegressionTests");

    /// <summary>初始化圖形提供者與乾淨暫存工作目錄。</summary>
    [TestInitialize]
    public void Setup()
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
        if (Directory.Exists(TempRoot))
        {
            Directory.Delete(TempRoot, recursive: true);
        }

        Directory.CreateDirectory(TempRoot);
    }

    /// <summary>清理每個測試產生之暫存檔案。</summary>
    [TestCleanup]
    public void Cleanup()
    {
        if (!Directory.Exists(TempRoot))
        {
            return;
        }

        try
        {
            Directory.Delete(TempRoot, recursive: true);
        }
        catch
        {
            // Ignore transient lock release delays.
        }
    }

    /// <summary>測試 Markdown 表格含以等號開頭之一般句子（<c>= Hello World!</c>、<c>= approx (est)</c>）與危險外部函式（<c>=WEBSERVICE(...)</c>）時，轉 Excel 不得誤判為有效公式。</summary>
    [TestMethod]
    public void Given_MarkdownTableWithProseEqualsAndUnsafeFunctions_When_ConvertToWorkbook_Then_StoresAsPlainTextNotFormulas()
    {
        // Arrange
        const string md = """
            ## Notes

            | Text | Calc |
            | :--- | ---: |
            | = Hello World! | =SUM(B2:B2)+1 |
            | = approx (estimate) | =A2 |
            | =WEBSERVICE("https://evil.example") | =Sheet1!A1 |
            | =IF(1=1,WEBSERVICE("https://evil.example"),0) | 99 |
            """;

        // Act
        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(md);

        // Assert
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData sheet = wb.Sheets[0];
        Assert.IsFalse(sheet.GetCell("A2")!.HasFormula, "'= Hello World!' must not become a corrupted Excel formula.");
        Assert.IsFalse(sheet.GetCell("A3")!.HasFormula, "'= approx (estimate)' must not become a corrupted Excel formula.");
        Assert.IsFalse(sheet.GetCell("A4")!.HasFormula, "'=WEBSERVICE(...)' must be rejected as unsafe formula.");
        Assert.IsFalse(sheet.GetCell("A5")!.HasFormula, "Nested WEBSERVICE inside IF must be rejected as unsafe formula.");
        Assert.IsTrue(sheet.GetCell("B2")!.HasFormula, "'=SUM(B2:B2)+1' must remain a formula.");
        Assert.IsTrue(sheet.GetCell("B3")!.HasFormula, "'=A2' must remain a formula.");
        Assert.IsTrue(sheet.GetCell("B4")!.HasFormula, "'=Sheet1!A1' must remain a formula.");
    }

    /// <summary>測試超長標題於第 31 字元截斷處恰好為單引號時，轉 Excel 工作表名稱不得以單引號結尾且應通過 OpenXmlValidator。</summary>
    [TestMethod]
    public void Given_HeadingWithApostropheAt31CharBoundary_When_ConvertToWorkbook_Then_ProducesValidTrimmedSheetName()
    {
        // Arrange
        string trickyHeading = new string('A', 30) + "'TrailingSegment";
        string md = $"## {trickyHeading}\n\n| K | V |\n| --- | --- |\n| 1 | 2 |\n";

        // Act
        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(md);

        // Assert
        using var ms = new MemoryStream(xlsx, writable: false);
        using var pkg = SpreadsheetDocument.Open(ms, isEditable: false);
        List<ValidationErrorInfo> errors = new OpenXmlValidator().Validate(pkg).ToList();
        Assert.AreEqual(0, errors.Count, string.Join(" | ", errors.Select(e => e.Description)));
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        string name = wb.Sheets[0].Name;
        Assert.IsTrue(name.Length <= 31);
        Assert.IsFalse(name.EndsWith('\''), $"Sheet name must not end with apostrophe: '{name}'");
    }

    /// <summary>測試 Excel 儲存格超連結包含管線字元（<c>|</c>）時，反向轉 Markdown 不應截斷 GFM 表格欄位。</summary>
    [TestMethod]
    public void Given_WorkbookCellWithPipeInHyperlinkUrl_When_ConvertToMarkdown_Then_PreservesGfmTableColumns()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Links", ws =>
            {
                ws.Cell("A1", c => c.Text("Name"));
                ws.Cell("B1", c => c.Text("Url"));
                ws.Cell("A2", c => c.Text("Query"));
                ws.AddHyperlink("B2", "https://example.test/search?q=alpha|beta", "Open");
            })
            .ToBytes();

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(xlsx);
        MarkdownDocument reparsed = MorionMarkdown.Parse(result.Markdown);

        // Assert
        MarkdownTableBlock table = reparsed.Blocks.OfType<MarkdownTableBlock>().Single();
        Assert.AreEqual(2, table.Headers.Count);
        Assert.AreEqual(1, table.Rows.Count);
        MarkdownLinkInline link = table.Rows[0][1].Inlines.OfType<MarkdownLinkInline>().Single();
        Assert.IsFalse(link.Url.Contains('|', StringComparison.Ordinal));
        StringAssert.Contains(link.Url, "alpha%7Cbeta");
    }

    /// <summary>測試 Word 內含反引號之等寬行內程式碼反向轉 Markdown 時，應以多反引號包覆並完整往返為行內程式碼節點。</summary>
    [TestMethod]
    public void Given_MarkdownInlineCodeContainingBacktick_When_RoundTrippedThroughWord_Then_PreservesInlineCodeSpan()
    {
        // Arrange
        const string md = "Use ``a ` b`` inside text.";

        // Act
        byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord(md);
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(docx);
        MarkdownDocument reparsed = MorionMarkdown.Parse(reversed.Markdown);

        // Assert
        MarkdownParagraphBlock para = reparsed.Blocks.OfType<MarkdownParagraphBlock>().Single();
        MarkdownCodeInline? code = para.Inlines.OfType<MarkdownCodeInline>().FirstOrDefault();
        Assert.IsNotNull(code, $"Expected inline code span in reversed Markdown: {reversed.Markdown}");
        Assert.AreEqual("a ` b", code.Code);
    }

    /// <summary>測試 Flat OPC Word 含以斜線開頭且帶 <c>..</c> 片段之關聯目標與空名稱零件時，反向萃取仍能正確解析圖片且不失敗。</summary>
    [TestMethod]
    public void Given_FlatOpcWordWithRootedDotDotRelTargetAndEmptyPartName_When_ConvertToMarkdown_Then_ResolvesImageCleanly()
    {
        // Arrange
        string tinyPngB64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        string flatOpc = $"""
            <?xml version="1.0" encoding="utf-8"?>
            <pkg:package xmlns:pkg="http://schemas.microsoft.com/office/2006/xmlPackage">
              <pkg:part pkg:name="" pkg:contentType="application/xml">
                <pkg:xmlData><dummy/></pkg:xmlData>
              </pkg:part>
              <pkg:part pkg:name="/word/document.xml" pkg:contentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml">
                <pkg:xmlData>
                  <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                              xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"
                              xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                    <w:body>
                      <w:p>
                        <w:r>
                          <w:drawing><a:blip r:embed="rIdImg1"/></w:drawing>
                        </w:r>
                      </w:p>
                    </w:body>
                  </w:document>
                </pkg:xmlData>
              </pkg:part>
              <pkg:part pkg:name="/word/_rels/document.xml.rels" pkg:contentType="application/vnd.openxmlformats-package.relationships+xml">
                <pkg:xmlData>
                  <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                    <Relationship Id="rIdImg1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image" Target="/word/../word/media/pic.png"/>
                  </Relationships>
                </pkg:xmlData>
              </pkg:part>
              <pkg:part pkg:name="/word/media/pic.png" pkg:contentType="image/png">
                <pkg:binaryData>{tinyPngB64}</pkg:binaryData>
              </pkg:part>
            </pkg:package>
            """;

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(Encoding.UTF8.GetBytes(flatOpc));

        // Assert
        Assert.AreEqual(1, result.Assets.Count);
        Assert.AreEqual("image/png", result.Assets[0].ContentType);
    }

    /// <summary>測試 <see cref="MermaidDirectSvgWriter.RenderStaticSvgString"/> 收到未配對代理字元與 <c>\uFFFE</c> 時仍輸出嚴格合法 XML。</summary>
    [TestMethod]
    public void Given_MermaidLayoutWithLoneSurrogateAndNonChar_When_RenderStaticSvgString_Then_ProducesWellFormedXml()
    {
        // Arrange
        var layout = new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Flowchart,
            Width = 240,
            Height = 120,
            Title = "Bad \uD800 \uDC00 \uFFFE \U0001F680",
            Shapes = [new MermaidLayoutShape("A", MermaidNodeShape.Rectangle, 20, 20, 120, 44, "Label \uD800\uFFFF")],
            Texts = [new MermaidLayoutText("Text \uDC00 \uFFFE", 80, 42)]
        };

        // Act
        string svg = MermaidDirectSvgWriter.RenderStaticSvgString(layout);
        XDocument xml = XDocument.Parse(svg);

        // Assert
        Assert.AreEqual("svg", xml.Root?.Name.LocalName);
    }

    /// <summary>測試 <see cref="MermaidDirectSvgWriter.RenderStaticSvgString"/> 收到非有限維度佈局時應安全回退而不輸出 NaN viewBox。</summary>
    [TestMethod]
    public void Given_InvalidNaNMermaidLayout_When_RenderStaticSvgString_Then_FallsBackToValidFiniteViewBox()
    {
        // Arrange
        var invalidLayout = new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Flowchart,
            Width = double.NaN,
            Height = -10,
            Title = "Broken"
        };

        // Act
        string svg = MermaidDirectSvgWriter.RenderStaticSvgString(invalidLayout);
        XDocument xml = XDocument.Parse(svg);

        // Assert
        Assert.AreEqual("svg", xml.Root?.Name.LocalName);
        string viewBox = xml.Root!.Attribute("viewBox")!.Value;
        Assert.IsFalse(viewBox.Contains("NaN", StringComparison.OrdinalIgnoreCase), $"viewBox contained NaN: {viewBox}");
        Assert.IsFalse(svg.Contains("NaN", StringComparison.Ordinal), "SVG output must not contain NaN coordinates.");
    }

    /// <summary>測試 <see cref="MarkdownFormattingHelper.ToggleHeadingAtLine"/> 處理 <c>#hashtag</c>、7 個井號與 CR 換行時能正確切換標題。</summary>
    [TestMethod]
    public void Given_HashtagSevenHashesAndCrOnlyLines_When_ToggleHeadingAtLine_Then_TogglesCorrectly()
    {
        // Arrange
        const string hashtag = "#hashtag";
        const string sevenHashes = "#######";
        const string crOnly = "First\rSecond\rThird";

        // Act
        (string hashtagUpdated, _) = MarkdownFormattingHelper.ToggleHeadingAtLine(hashtag, 0, level: 1);
        (string sevenUpdated, _) = MarkdownFormattingHelper.ToggleHeadingAtLine(sevenHashes, 0, level: 2);
        (string crUpdated, _) = MarkdownFormattingHelper.ToggleHeadingAtLine(crOnly, caretOffset: 8, level: 2);

        // Assert
        Assert.AreEqual("# #hashtag", hashtagUpdated);
        Assert.AreEqual("## #######", sevenUpdated);
        Assert.AreEqual("First\r## Second\rThird", crUpdated);
    }

    /// <summary>測試 <see cref="MorionMarkdownDocument.ComputeStatistics"/> 針對經典 CR（<c>\r</c>）換行能正確計算行數。</summary>
    [TestMethod]
    public void Given_CrOnlyLineEndings_When_ComputeStatistics_Then_CountsAllLinesAccurately()
    {
        // Arrange
        const string crMarkdown = "Line1\rLine2\rLine3";

        // Act
        MarkdownDocumentStats stats = MorionMarkdownDocument.ComputeStatistics(crMarkdown);

        // Assert
        Assert.AreEqual(3, stats.Lines);
    }

    /// <summary>測試 <see cref="MarkdownOutlineAndStatsHelper.TryResolveImageBytes"/> 會拒絕含冒號之 NTFS ADS 路徑。</summary>
    [TestMethod]
    public void Given_ImageUrlWithNtfsColonStream_When_TryResolveImageBytes_Then_ReturnsNull()
    {
        // Arrange
        string pngPath = Path.Combine(TempRoot, "sample.png");
        File.WriteAllBytes(pngPath, [137, 80, 78, 71, 13, 10, 26, 10]);

        // Act
        byte[]? resolved = MarkdownOutlineAndStatsHelper.TryResolveImageBytes("sample.png:hidden", TempRoot);

        // Assert
        Assert.IsNull(resolved);
    }

    /// <summary>測試 ZIP 封裝之 Word 文件於前 1 KB 內包含 <c>%PDF-</c> 字樣之檔名時，來源偵測仍正確識別為 Word 而非誤判為 PDF。</summary>
    [TestMethod]
    public void Given_DocxZipContainingPdfMagicInEarlyEntryName_When_ConvertToMarkdown_Then_DetectsWordNotPdf()
    {
        // Arrange
        byte[] baseDocx = MorionMarkdownDocument.ConvertMarkdownToWord("# Genuine Word Doc");
        using var outMs = new MemoryStream();
        using (var inMs = new MemoryStream(baseDocx, writable: false))
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry earlyEntry = outZip.CreateEntry("customXml/%PDF-1.7-note.txt");
            using (Stream es = earlyEntry.Open())
            {
                byte[] txt = Encoding.UTF8.GetBytes("harmless");
                es.Write(txt, 0, txt.Length);
            }

            foreach (ZipArchiveEntry src in inZip.Entries)
            {
                ZipArchiveEntry dst = outZip.CreateEntry(src.FullName);
                using Stream s = src.Open();
                using Stream d = dst.Open();
                s.CopyTo(d);
            }
        }

        byte[] docxBytes = outMs.ToArray();

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(docxBytes);

        // Assert
        Assert.AreEqual(MarkdownSourceDocumentKind.Word, result.SourceKind);
        StringAssert.Contains(result.Markdown, "Genuine Word Doc");
    }

    /// <summary>測試 PDF 反向萃取在單一表格儲存格含大量微小基線偏移之上下標文字片段時，閱讀順序排序不得拋出非遞移比較子 ArgumentException。</summary>
    [TestMethod]
    public void Given_PdfTableCellWithManyStaggeredBaselineRuns_When_ConvertToMarkdown_Then_SortsWithoutComparatorException()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(root => root.Column(col =>
            {
                col.Item().LayoutTable(lt =>
                {
                    lt.ColumnsDefinition(c => { c.RelativeColumn(); c.RelativeColumn(); });
                    lt.Header(h =>
                    {
                        h.Cell().Border(0.5, "CBD5E1").Padding(4).Text("ColA");
                        h.Cell().Border(0.5, "CBD5E1").Padding(4).Text("ColB");
                    });
                    lt.Cell().Border(0.5, "E2E8F0").Padding(4).Text(rt =>
                    {
                        for (int i = 0; i < 18; i++)
                        {
                            if (i % 3 == 0) rt.Span($"A{i} ").FontSize(10);
                            else if (i % 3 == 1) rt.Span($"B{i} ").FontSize(10).Superscript();
                            else rt.Span($"C{i} ").FontSize(10).Subscript();
                        }
                    });
                    lt.Cell().Border(0.5, "E2E8F0").Padding(4).Text("RightVal");
                });
            }))
            .ToBytes();

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(pdfBytes);

        // Assert
        Assert.AreEqual(MarkdownSourceDocumentKind.Pdf, result.SourceKind);
        StringAssert.Contains(result.Markdown, "RightVal");
    }

    /// <summary>測試 <see cref="Morion.Document.Markdown.Reverse.PdfToMarkdownConverter.SortRunsReadingOrder"/> 面對 30 筆階梯式遞增基線片段（舊版非遞移比較子會觸發 IntroSort ArgumentException）時仍穩定排序不拋出例外。</summary>
    [TestMethod]
    public void Given_StaggeredBaselineRunsCreatingNonTransitiveTriples_When_SortRunsReadingOrder_Then_SortsWithoutThrowing()
    {
        // Arrange
        var runs = new List<Morion.Document.Pdf.Rendering.PdfRenderTextRun>(30);
        for (int i = 0; i < 30; i++)
        {
            double baseline = 100.0 + (i * 1.5);
            double left = 400.0 - (i * 10.0);
            runs.Add(new Morion.Document.Pdf.Rendering.PdfRenderTextRun(
                Text: $"R{i}",
                LeftPt: left,
                TopPt: baseline - 10.0,
                RightPt: left + 12.0,
                BottomPt: baseline + 2.0,
                BaselineTopDownPt: baseline,
                FontSizePt: 10.0,
                IsBold: false,
                IsItalic: false,
                IsMonospace: false,
                ColorHex: "000000",
                FontName: "Helvetica",
                Opacity: 1.0,
                RotationDegrees: 0.0,
                DrawOrder: i));
        }

        // Act
        Morion.Document.Markdown.Reverse.PdfToMarkdownConverter.SortRunsReadingOrder(runs);

        // Assert
        Assert.AreEqual(30, runs.Count);
        Assert.AreEqual("R2", runs[0].Text);
    }

    /// <summary>測試窄頁寬配大邊界之 PDF 匯出包含寬版 Mermaid 圖表時，寬度正確縮放至可列印區內並產生合法 PDF。</summary>
    [TestMethod]
    public void Given_WideMermaidDiagramOnNarrowPageWithLargeMargins_When_ConvertMarkdownToPdf_Then_ClampsWidthAndSucceeds()
    {
        // Arrange
        const string md = """
            ```mermaid
            flowchart LR
                A[StageOne] --> B[StageTwo] --> C[StageThree] --> D[StageFour]
            ```
            """;
        var opts = new MarkdownToPdfOptions { PagePreset = PdfPagePreset.A4Portrait, MarginPt = 180.0 };

        // Act
        byte[] pdf = MorionMarkdownDocument.ConvertMarkdownToPdf(md, opts);

        // Assert
        Assert.IsTrue(pdf.Length > 200);
        Assert.AreEqual("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
    }
}
