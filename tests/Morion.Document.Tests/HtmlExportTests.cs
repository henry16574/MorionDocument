using System;
using System.IO;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Export;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class HtmlExportTests
{
    private static readonly double[] WordRevSeries = [10.0, 25.0];
    private static readonly double[] PptxPieSeries = [60.0, 40.0];
    private static readonly double[] XlsxTrendSeries = [1250.5, 900.0];
    private static readonly double[] ChartSvgSeries = [12.0, 24.0, 18.0];

    /// <summary>
    /// 測試 Word 文件匯出 HTML5 時，應正確輸出標題書籤、文字樣式、合併儲存格表格、Base64 圖片、SVG 圖表、浮水印、註腳、批註與安全連結過濾。
    /// </summary>
    [TestMethod]
    public void Given_RichWordDocument_When_ConvertingToHtml_Then_RendersSemanticsSvgWatermarkAndSafeLinks()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(24, 16);
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("HTML Spec <2026>").Author("Alice").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Header Banner")
            .WithFooter("Footer Notice")
            .WithWatermark("CONFIDENTIAL", w => w.Color("#999999").Opacity(0.25))
            .WithBackgroundColor("#F8FAFC")
            .AddHeading("Section One", 1, bookmarkName: "sec_one")
            .AddParagraph(p => p
                .AddRun("Bold", r => r.Bold())
                .AddRun(" Italic", r => r.Italic())
                .AddRun(" Under", r => r.Underline())
                .AddRun(" Del", r => r.Strikethrough())
                .AddRun(" Mark", r => r.Highlight(WordHighlightColor.Yellow).Color("#107C10"))
                .AddHyperlink("SafeLink", "https://example.com/docs?a=1&b=2")
                .AddHyperlink("BadLink", "javascript:alert(1)")
                .AddFootnote("Footnote detail.")
                .AddComment("Anchor", "Review note.", "Bob"))
            .AddBulletList("Item A", "Item B")
            .AddTable(t => t
                .Style(WordTablePreset.HeaderAccent)
                .AddHeaderRow("Col1", "Col2")
                .AddRow(r => r.AddCell("Merged", c => c.ColSpan(2).Shading("#EBF3FC"))))
            .AddImage(png, i => i.AltText("Sample <Img>"))
            .AddChart(c => c.Type(ChartType.Bar).Title("Sales <Q1>").Categories("Jan", "Feb").AddSeries("Rev", WordRevSeries))
            .ToBytes();

        // Act
        string html = OoxmlHtmlExporter.ConvertToHtml(docx, new OoxmlHtmlExportOptions { DarkMode = true });

        // Assert
        StringAssert.Contains(html, "<!DOCTYPE html>");
        StringAssert.Contains(html, "<title>HTML Spec &lt;2026&gt;</title>");
        StringAssert.Contains(html, "<h1 id=\"sec_one\">");
        StringAssert.Contains(html, "<strong>Bold</strong>");
        StringAssert.Contains(html, "<em> Italic</em>");
        StringAssert.Contains(html, "<u> Under</u>");
        StringAssert.Contains(html, "<del> Del</del>");
        StringAssert.Contains(html, "<mark ");
        StringAssert.Contains(html, "href=\"https://example.com/docs?a=1&amp;b=2\"");
        Assert.IsFalse(html.Contains("javascript:alert", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(html, "colspan=\"2\"");
        StringAssert.Contains(html, "data:image/png;base64,");
        StringAssert.Contains(html, "<svg viewBox=\"0 0 640 360\"");
        StringAssert.Contains(html, "CONFIDENTIAL");
        StringAssert.Contains(html, "Footnote detail.");
        StringAssert.Contains(html, "Review note.");
        StringAssert.Contains(html, "#1F1F1F");
    }

    /// <summary>
    /// 測試 PowerPoint 簡報匯出 HTML5 時，應產生 16:9 投影片舞台、漸層與圖片背景、圖形、表格、SVG 圖表及講者備忘稿。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithGradientBackgroundChartTableAndNotes_When_ConvertingToHtml_Then_RendersSlidesAndNotes()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(20, 20);
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Deck Export").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTitleSlide(t => t
                .Title("Welcome & Overview")
                .Subtitle("FY26")
                .BackgroundGradient("#0F6CBD", "#115EA3", 135.0)
                .WithSpeakerNotes("Opening remarks."))
            .AddSlide(s => s
                .Title("Metrics Slide")
                .BackgroundImage(png, 0.5)
                .AddBadge("KPI", 0.8, 1.3)
                .AddTable(t => t.AddHeaderRow("Metric", "Score").AddRow("Uptime", "99.9%"), 0.8, 2.0, 5.0, 2.0)
                .AddChart(c => c.Type(ChartType.Pie).Title("Share").Categories("A", "B").AddSeries("S", PptxPieSeries), 6.2, 1.8, 6.0, 4.0)
                .WithSpeakerNotes("Explain metrics."))
            .ToBytes();

        // Act
        string html = OoxmlHtmlExporter.ConvertToHtml(pptx, new OoxmlHtmlExportOptions { TitleOverride = "Custom Deck" });

        // Assert
        StringAssert.Contains(html, "<title>Custom Deck</title>");
        StringAssert.Contains(html, "aspect-ratio: 13.333 / 7.5");
        StringAssert.Contains(html, "linear-gradient(");
        StringAssert.Contains(html, "background-image:url('data:image/png;base64,");
        StringAssert.Contains(html, "Welcome &amp; Overview");
        StringAssert.Contains(html, "<svg viewBox=\"0 0 640 360\"");
        StringAssert.Contains(html, "Opening remarks.");
        StringAssert.Contains(html, "Explain metrics.");
    }

    /// <summary>
    /// 測試 Excel 活頁簿匯出 HTML5 時，應包含多分頁切換標籤與腳本、標籤色彩標記、合併儲存格、數字靠右對齊、條件式格式與圖表。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithMultipleSheetsFormattingAndChart_When_ConvertingToHtml_Then_RendersInteractiveTabsAndCharts()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("Finance Report").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Summary", ws => ws
                .WithTabColor("#0F6CBD")
                .WithWatermark("INTERNAL")
                .AddHeaderRow("Region", "Revenue")
                .AddRow("North", 1250.5)
                .AddRow("South", 900.0)
                .Cell("A5", c => c.Text("Merged Foot"))
                .MergeCells("A5:B5")
                .AddHyperlink("A6", "https://example.com/report", "Download")
                .AddHyperlink("B6", "javascript:evil()", "Blocked")
                .AddConditionalFormatting("B2:B3", cf => cf.DataBar("#0F6CBD"))
                .AddChart(c => c.Type(ChartType.Line).Title("Trend").Categories("North", "South").AddSeries("Rev", XlsxTrendSeries), "D1", "I12"))
            .AddSheet("Details", ws => ws
                .WithTabColor("#107C10")
                .AddHeaderRow("Item", "Count")
                .AddRow("Widget", 42))
            .ToBytes();

        // Act
        using var ms = new MemoryStream(xlsx);
        string html = OoxmlHtmlExporter.ConvertToHtml(ms);

        // Assert
        StringAssert.Contains(html, "data-sheet-tab=\"sheet-panel-0\"");
        StringAssert.Contains(html, "data-sheet-tab=\"sheet-panel-1\"");
        StringAssert.Contains(html, "border-bottom:3px solid #0F6CBD");
        StringAssert.Contains(html, "colspan=\"2\"");
        StringAssert.Contains(html, "class=\"wb-num\"");
        StringAssert.Contains(html, "wb-databar-fill");
        StringAssert.Contains(html, "href=\"https://example.com/report\"");
        Assert.IsFalse(html.Contains("javascript:evil", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(html, "<svg viewBox=\"0 0 640 360\"");
        StringAssert.Contains(html, "INTERNAL");
        StringAssert.Contains(html, "<script>");
    }

    /// <summary>
    /// 測試 OoxmlChartSvgRenderer 直接渲染長條圖、折線圖、區域圖、圓餅圖與甜甜圈圖時，皆應輸出有效 640x360 SVG。
    /// </summary>
    [TestMethod]
    [DataRow(ChartType.Column)]
    [DataRow(ChartType.StackedColumn)]
    [DataRow(ChartType.Bar)]
    [DataRow(ChartType.Line)]
    [DataRow(ChartType.Area)]
    [DataRow(ChartType.Pie)]
    [DataRow(ChartType.Doughnut)]
    public void Given_ChartSpaceXml_When_RenderingChartSvg_Then_OutputsValidViewBoxSvg(ChartType chartType)
    {
        // Arrange
        var builder = new ChartBuilder().Title($"Chart {chartType}").Categories("Q1", "Q2", "Q3").AddSeries("SeriesA", ChartSvgSeries);
        builder.Type(chartType);
        if (chartType == ChartType.Doughnut)
        {
            builder.HoleSizePercent(55);
        }

        XDocument chartDoc = ChartXmlWriter.BuildChartSpaceXml(builder);

        // Act
        string svg = OoxmlChartSvgRenderer.RenderChartSvg(chartDoc);

        // Assert
        StringAssert.StartsWith(svg, "<svg viewBox=\"0 0 640 360\"");
        StringAssert.EndsWith(svg, "</svg>");
        StringAssert.Contains(svg, $"Chart {chartType}");
    }

    /// <summary>
    /// 測試 OoxmlHtmlExporter.SaveAsHtml 應將完整 UTF-8 HTML 寫入指定磁碟路徑。
    /// </summary>
    [TestMethod]
    public void Given_InputPackageFile_When_SavingAsHtml_Then_WritesValidHtmlFile()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), "MorionDocument_HtmlExportTest");
        Directory.CreateDirectory(tempDir);
        string docxPath = Path.Combine(tempDir, "sample.docx");
        string htmlPath = Path.Combine(tempDir, "out", "sample.html");

        try
        {
            MorionDocument.CreateWord().AddParagraph("Saved HTML check").Save(docxPath);

            // Act
            OoxmlHtmlExporter.SaveAsHtml(docxPath, htmlPath);

            // Assert
            Assert.IsTrue(File.Exists(htmlPath));
            string content = File.ReadAllText(htmlPath, Encoding.UTF8);
            StringAssert.Contains(content, "Saved HTML check");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
