using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Html;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證純託管 HTML5 + CSS3 轉 PDF 引擎（DOM 容錯解析、CSS 優先權、@page、Flex/Grid、跨頁表格、Data URI 圖片、內嵌 SVG、安全隔離與合規直通）。
/// </summary>
[TestClass]
public sealed class HtmlToPdfConverterTests
{
    /// <summary>
    /// 測試標準 HTML5 標題、行內富文字、超連結與 HTML 實體轉為 PDF 後，應可擷取文字並自動產生 /Outlines 書籤。
    /// </summary>
    [TestMethod]
    public void Given_Html5ArticleWithHeadingsAndEntities_When_ConvertHtmlToPdf_Then_ExtractsTextAndEmitsBookmarks()
    {
        // Arrange
        string html = """
            <!DOCTYPE html>
            <html>
              <head><title>Quarterly Summary</title></head>
              <body>
                <h1>Executive Overview</h1>
                <p>Revenue grew &amp; <b>net margin</b> reached <i>18%</i> per <a href="https://example.com">report</a>.</p>
                <h2>Key Metrics</h2>
                <ul><li>Latency &lt; 12ms</li><li>Zero NuGet deps &copy; 2026</li></ul>
              </body>
            </html>
            """;

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html);

        // Assert
        string text = MorionDocument.ExtractPdfText(pdf);
        StringAssert.Contains(text, "Executive Overview");
        StringAssert.Contains(text, "Revenue grew &");
        StringAssert.Contains(text, "Zero NuGet deps");
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsTrue(doc.Catalog is not null && doc.Catalog.ContainsKey("Outlines"));
        Assert.IsTrue(doc.GetPage(1).PageDict.ContainsKey("Annots"));
    }

    /// <summary>
    /// 測試容錯 HTML5 解析器遇到未閉合的 p/li 標籤與 br/hr 空標籤時，應正常組樹並完成排版輸出。
    /// </summary>
    [TestMethod]
    public void Given_LenientHtmlWithUnclosedParagraphsAndVoidTags_When_ConvertHtmlToPdf_Then_SucceedsCleanly()
    {
        // Arrange
        string html = "<p>First line<br>Second line<p>Next paragraph<hr><ul><li>Alpha<li>Beta</ul>";

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html);

        // Assert
        string text = MorionDocument.ExtractPdfText(pdf);
        StringAssert.Contains(text, "First line");
        StringAssert.Contains(text, "Next paragraph");
        StringAssert.Contains(text, "Alpha");
        StringAssert.Contains(text, "Beta");
    }

    /// <summary>
    /// 測試 CSS @page 規則指定 letter landscape 與邊界時，輸出 PDF 頁面尺寸應精準反映 792 x 612 pt。
    /// </summary>
    [TestMethod]
    public void Given_CssAtPageLetterLandscape_When_ConvertHtmlToPdf_Then_AppliesPageDimensions()
    {
        // Arrange
        string html = """
            <style>
              @page { size: letter landscape; margin: 36pt; }
            </style>
            <p>Landscape sheet</p>
            """;

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html);

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.AreEqual(1, doc.PageCount);
        Assert.AreEqual(792.0, doc.GetPage(1).WidthPt, 0.5);
        Assert.AreEqual(612.0, doc.GetPage(1).HeightPt, 0.5);
    }

    /// <summary>
    /// 測試 CSS 選擇器權重（#id > .class > tag 與 inline style）與背景漸變/圓角盒模型套用正常不發生衝突。
    /// </summary>
    [TestMethod]
    public void Given_CssSpecificityAndDecorations_When_ConvertHtmlToPdf_Then_RendersStyledBoxes()
    {
        // Arrange
        string html = """
            <style>
              div { padding: 8px; color: #111111; }
              .card { background: linear-gradient(135deg, #EFF6FF, #DBEAFE); border: 1pt solid #3B82F6; border-radius: 6pt; }
              #hero { box-shadow: 0 2pt 4pt rgba(15, 23, 42, 0.25); }
            </style>
            <div id="hero" class="card" style="margin-bottom: 10pt;">Styled KPI Card</div>
            """;

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html);

        // Assert
        string text = MorionDocument.ExtractPdfText(pdf);
        StringAssert.Contains(text, "Styled KPI Card");
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsTrue(doc.GetPage(1).EffectiveResources.ContainsKey("Shading"));
    }

    /// <summary>
    /// 測試 CSS Flexbox (display: flex) 與 CSS Grid (display: grid + repeat) 排版容器應正常渲染所有子項目。
    /// </summary>
    [TestMethod]
    public void Given_HtmlWithFlexRowAndCssGrid_When_ConvertHtmlToPdf_Then_RendersAllChildCells()
    {
        // Arrange
        string html = """
            <div style="display: flex; gap: 12pt;">
              <div style="width: 140pt; background: #F1F5F9; padding: 6pt;">Left Sidebar</div>
              <div style="flex: 1; padding: 6pt;">Main Content Panel</div>
            </div>
            <div style="display: grid; grid-template-columns: repeat(2, 1fr); gap: 8pt; margin-top: 10pt;">
              <div>Grid Cell 1</div><div>Grid Cell 2</div>
              <div>Grid Cell 3</div><div>Grid Cell 4</div>
            </div>
            """;

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html);

        // Assert
        string text = MorionDocument.ExtractPdfText(pdf);
        StringAssert.Contains(text, "Left Sidebar");
        StringAssert.Contains(text, "Main Content Panel");
        StringAssert.Contains(text, "Grid Cell 1");
        StringAssert.Contains(text, "Grid Cell 4");
    }

    /// <summary>
    /// 測試包含 thead、colspan、rowspan 的大型 HTML 表格跨頁時，應自動分頁並於每頁重複表頭。
    /// </summary>
    [TestMethod]
    public void Given_MultiPageHtmlTableWithTheadAndSpans_When_ConvertHtmlToPdf_Then_RepeatsHeaderAcrossPages()
    {
        // Arrange
        var sb = new StringBuilder();
        sb.Append("<table border=\"1\"><thead><tr><th colspan=\"2\">Repeating Audit Header</th></tr></thead><tbody>");
        sb.Append("<tr><td rowspan=\"2\">Grouped Row</td><td>Detail A</td></tr>");
        sb.Append("<tr><td>Detail B</td></tr>");
        for (int i = 1; i <= 45; i++)
            sb.Append(CultureInfo.InvariantCulture, $"<tr><td>Row {i}</td><td>Value {i}</td></tr>");
        sb.Append("</tbody></table>");

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(sb.ToString());

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsTrue(doc.PageCount >= 2);
        StringAssert.Contains(doc.GetPage(1).ExtractText(), "Repeating Audit Header");
        StringAssert.Contains(doc.GetPage(2).ExtractText(), "Repeating Audit Header");
    }

    /// <summary>
    /// 測試 Data URI base64 圖片與大小寫敏感的內嵌向量 SVG 應正確嵌入 PDF 資源。
    /// </summary>
    [TestMethod]
    public void Given_HtmlWithDataUriImageAndInlineSvg_When_ConvertHtmlToPdf_Then_EmbedsImageAndSvg()
    {
        // Arrange
        string base64Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        string html = $"""
            <p>Visual Assets</p>
            <img src="data:image/png;base64,{base64Png}" width="40pt" height="40pt" alt="Pixel Dot" />
            <svg width="120" height="60" viewBox="0 0 120 60">
              <defs><linearGradient id="g1" x1="0" y1="0" x2="1" y2="0"><stop offset="0%" stop-color="#2563EB"/><stop offset="100%" stop-color="#10B981"/></linearGradient></defs>
              <rect x="4" y="4" width="112" height="52" fill="url(#g1)"/>
            </svg>
            """;

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html);

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsTrue(doc.GetPage(1).GetImages().Count >= 1);
        Assert.IsTrue(doc.GetPage(1).EffectiveResources.ContainsKey("Shading"));
    }

    /// <summary>
    /// 測試 CSS page-break-before: always 與重複 HeaderHtml/FooterHtml 應正確換頁並解析頁碼代符。
    /// </summary>
    [TestMethod]
    public void Given_PageBreakBeforeAndHeaderFooterHtml_When_ConvertHtmlToPdf_Then_SplitsPagesWithPageNumbers()
    {
        // Arrange
        string html = """
            <div>Page One Content</div>
            <div style="page-break-before: always; break-inside: avoid;">Page Two Content</div>
            """;
        var opts = new HtmlToPdfOptions
        {
            HeaderHtml = "<div>Confidential Header</div>",
            FooterHtml = "<div>Page {PageNumber} / {TotalPages}</div>"
        };

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html, opts);

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.AreEqual(2, doc.PageCount);
        string p1 = doc.GetPage(1).ExtractText();
        string p2 = doc.GetPage(2).ExtractText();
        StringAssert.Contains(p1, "Page One Content");
        StringAssert.Contains(p1, "Page 1 / 2");
        StringAssert.Contains(p2, "Page Two Content");
        StringAssert.Contains(p2, "Page 2 / 2");
    }

    /// <summary>
    /// 測試安全防線：script 內容不得輸出至 PDF 內文，且 AllowLocalFileImages=false 時不得讀取本機檔案。
    /// </summary>
    [TestMethod]
    public void Given_ScriptTagAndLocalFileImageDisabled_When_ConvertHtmlToPdf_Then_SkipsScriptAndLocalImage()
    {
        // Arrange
        string tempPng = Path.Combine(Path.GetTempPath(), $"morion-html-sec-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(tempPng, Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="));
        try
        {
            string html = $"""
                <script>alert('SECRET_SCRIPT_PAYLOAD');</script>
                <p>Safe Body</p>
                <img src="{Path.GetFileName(tempPng)}" alt="Blocked" />
                """;
            var opts = new HtmlToPdfOptions
            {
                BaseDirectory = Path.GetTempPath(),
                AllowLocalFileImages = false
            };

            // Act
            byte[] pdf = MorionDocument.ConvertHtmlToPdf(html, opts);

            // Assert
            string text = MorionDocument.ExtractPdfText(pdf);
            StringAssert.Contains(text, "Safe Body");
            Assert.IsFalse(text.Contains("SECRET_SCRIPT_PAYLOAD", StringComparison.Ordinal));
            using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
            Assert.AreEqual(0, doc.GetPage(1).GetImages().Count);
        }
        finally
        {
            if (File.Exists(tempPng)) File.Delete(tempPng);
        }
    }

    /// <summary>
    /// 測試設定 PdfA3b 與 PdfUa2 合規直通選項時，HTML 轉換產出應通過 PdfA3b 與 PdfUa2 預檢。
    /// </summary>
    [TestMethod]
    public void Given_HtmlWithPdfA3bAndPdfUa2Options_When_ConvertHtmlToPdf_Then_PassesBothAudits()
    {
        // Arrange
        string html = "<h1>Accessible Archival HTML</h1><p>Structured content for ISO 14289-2.</p>";
        var opts = new HtmlToPdfOptions
        {
            Title = "HTML Compliance Report",
            PdfAConformance = PdfAConformanceLevel.PdfA3b,
            PdfUaConformance = PdfUaConformanceLevel.PdfUa2,
            LanguageTag = "en-US"
        };

        // Act
        byte[] pdf = MorionDocument.ConvertHtmlToPdf(html, opts);
        PdfConformanceAuditReport a3 = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA3b);
        PdfConformanceAuditReport ua2 = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfUa2);

        // Assert
        Assert.IsTrue(a3.IsCompliant, string.Join(" | ", a3.Findings.Select(f => f.Message)));
        Assert.IsTrue(ua2.IsCompliant, string.Join(" | ", ua2.Findings.Select(f => f.Message)));
    }

    /// <summary>
    /// 測試傳入 null HTML 字串時，應立即拋出 ArgumentNullException（反面參數防禦測試）。
    /// </summary>
    [TestMethod]
    public void Given_NullHtml_When_ConvertHtmlToPdf_Then_ThrowsArgumentNullException()
    {
        // Arrange
        string? html = null;

        // Act
        Action act = () => MorionDocument.ConvertHtmlToPdf(html!);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    /// <summary>
    /// 測試非同步 ConvertHtmlToPdfAsync 在傳入已取消權杖時，應拋出 TaskCanceledException（Async 取消測試）。
    /// </summary>
    [TestMethod]
    public async Task Given_CanceledToken_When_ConvertHtmlToPdfAsync_Then_ThrowsTaskCanceledException()
    {
        // Arrange
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act
        Func<Task> act = async () => await MorionDocument.ConvertHtmlToPdfAsync("<p>Test</p>", cancellationToken: cts.Token);

        // Assert
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(act);
    }
}
