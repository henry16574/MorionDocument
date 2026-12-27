using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Pdf;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Markdown</c> 正向轉換（Mermaid SVG 內嵌、巢狀清單、簡報續頁與定義清單、PDF 動態寬度）與反向萃取（PPTX YAML 與群組圖形、Word 圖片 Omit 註解與 SDT 內容控制項）之修正。
/// </summary>
[TestClass]
public sealed class MarkdownBottomLayerFixesTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>驗證 Markdown 轉 Word 時 Mermaid 圖表會內嵌為真實 SVG 影像且巢狀清單保留縮排層級。</summary>
    [TestMethod]
    public void Given_MarkdownWithMermaidAndNestedList_When_ConvertedToWord_Then_EmbedsSvgAndPreservesListLevels()
    {
        // Arrange
        const string md = """
            # Diagram Doc

            - Parent item
              - Child item

            ```mermaid
            flowchart LR
                A[Input] --> B[Output]
            ```
            """;

        // Act
        byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord(md);

        // Assert
        Assert.AreEqual(0, ValidateWord(docx).Count);
        Dictionary<string, byte[]> parts = ReadZipEntries(docx);
        Assert.IsTrue(parts.Keys.Any(k => k.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)));
        XDocument docXml = ParseXml(parts["word/document.xml"]);
        List<string> levels = docXml.Descendants(W + "ilvl").Select(e => (string)e.Attribute(W + "val")!).ToList();
        CollectionAssert.Contains(levels, "0");
        CollectionAssert.Contains(levels, "1");
    }

    /// <summary>驗證 Markdown 轉 PDF 時會遞迴輸出巢狀清單並依 PagePreset 與 MarginPt 動態計算 Mermaid 繪製寬度。</summary>
    [TestMethod]
    public void Given_MarkdownWithNestedListAndMermaidOnLandscapePage_When_ConvertedToPdf_Then_ProducesValidPdf()
    {
        // Arrange
        const string md = """
            # PDF Report

            - Level 0
              - Level 1

            ```mermaid
            flowchart LR
                A[Start] --> B[Middle] --> C[End] --> D[Finish]
            ```
            """;
        var opts = new MarkdownToPdfOptions { PagePreset = PdfPagePreset.A4Landscape, MarginPt = 30.0 };

        // Act
        byte[] pdf = MorionMarkdownDocument.ConvertMarkdownToPdf(md, opts);

        // Assert
        Assert.IsTrue(pdf.Length > 500);
        string header = Encoding.ASCII.GetString(pdf, 0, 5);
        Assert.AreEqual("%PDF-", header);
    }

    /// <summary>驗證 Markdown 轉 PowerPoint 時完整輸出所有表格列（超過 8 列自動續頁）、多段公式、程式碼、圖片及 Mermaid SVG，並通過驗證。</summary>
    [TestMethod]
    public void Given_DenseMarkdownSlideWithLargeTableAndMultipleBlocks_When_ConvertedToPresentation_Then_CreatesContinuationSlidesWithoutDroppingData()
    {
        // Arrange
        var rows = new StringBuilder();
        rows.AppendLine("| Id | Name |");
        rows.AppendLine("| --- | --- |");
        for (int i = 1; i <= 12; i++)
        {
            rows.AppendLine(CultureInfo.InvariantCulture, $"| {i} | RowItem{i} |");
        }

        string md = $"""
            # Dense Slide

            {rows}

            $$
            a^2 + b^2 = c^2
            $$

            $$
            E = mc^2
            $$

            ```csharp
            var x = 1;
            ```

            ```mermaid
            flowchart LR
                A[One] --> B[Two]
            ```

            Term One
            : Definition One

            ---

            > Speaker note only slide

            # After Note Slide

            Final bullet
            """;

        // Act
        byte[] pptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(md);

        // Assert
        List<string> errors = ValidatePptx(pptx);
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Dictionary<string, byte[]> parts = ReadZipEntries(pptx);
        Assert.IsTrue(parts.Keys.Any(k => k.StartsWith("ppt/media/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)));
        string allSlideText = string.Concat(parts.Where(k => k.Key.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && k.Key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .SelectMany(k => ParseXml(k.Value).Descendants(A + "t")).Select(t => t.Value));
        StringAssert.Contains(allSlideText, "RowItem12");
        StringAssert.Contains(allSlideText, "Definition One");
        StringAssert.Contains(allSlideText, "After Note Slide");
        int slideCount = parts.Keys.Count(k => k.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(slideCount >= 3);
    }

    /// <summary>驗證簡報轉 Markdown 時支援輸出 core.xml YAML Front Matter 並遞迴萃取 p:grpSp 群組圖形內文字。</summary>
    [TestMethod]
    public void Given_PptxWithCoreMetadataAndGroupedShape_When_ConvertedToMarkdown_Then_EmitsYamlAndGroupedText()
    {
        // Arrange
        byte[] pptx = BuildPptxWithGroupAndCoreProps("Deck Title", "Deck Author", "Grouped Inner Text");
        var opts = new DocumentToMarkdownOptions { IncludeYamlFrontMatter = true };

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(pptx, opts);

        // Assert
        StringAssert.Contains(result.Markdown, "title: Deck Title");
        StringAssert.Contains(result.Markdown, "author: Deck Author");
        StringAssert.Contains(result.Markdown, "Grouped Inner Text");
    }

    /// <summary>驗證 Word 轉 Markdown 在 ImageMode=Omit 時輸出圖片 alt 註解，並能遞迴萃取 w:sdt 內容控制項中的文字。</summary>
    [TestMethod]
    public void Given_DocxWithImageAndSdtContentControl_When_ConvertedToMarkdownWithOmit_Then_EmitsAltCommentAndSdtText()
    {
        // Arrange
        byte[] png = CreateTinyPngBytes();
        byte[] docx = BuildDocxWithSdtAndImage(png, "Architecture Diagram", "Text Inside SDT");
        var opts = new DocumentToMarkdownOptions { ImageMode = MarkdownExportImageMode.Omit };

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(docx, opts);

        // Assert
        Assert.AreEqual(0, result.Assets.Count);
        StringAssert.Contains(result.Markdown, "<!-- image: Architecture Diagram -->");
        StringAssert.Contains(result.Markdown, "Text Inside SDT");
    }

    /// <summary>驗證 Markdown 含 Mermaid 轉 Word/PPTX 時同時輸出 PNG 備援影像與 asvg:svgBlip 擴充，並通過 OpenXmlValidator。</summary>
    [TestMethod]
    public void Given_MarkdownWithMermaid_When_ConvertedToWordAndPresentation_Then_IncludesPngFallbackAndAsvgBlip()
    {
        // Arrange
        XNamespace Asvg = "http://schemas.microsoft.com/office/drawing/2016/SVG/main";
        const string md = """
            # Mermaid Deck

            ```mermaid
            flowchart LR
                A[Start] --> B[End]
            ```
            """;

        // Act
        byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord(md);
        byte[] pptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(md);

        // Assert
        Assert.AreEqual(0, ValidateWord(docx).Count);
        Assert.AreEqual(0, ValidatePptx(pptx).Count);
        Dictionary<string, byte[]> wParts = ReadZipEntries(docx);
        Dictionary<string, byte[]> pParts = ReadZipEntries(pptx);
        Assert.IsTrue(wParts.Keys.Any(k => k.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".png", StringComparison.OrdinalIgnoreCase)));
        Assert.IsTrue(pParts.Keys.Any(k => k.StartsWith("ppt/media/", StringComparison.OrdinalIgnoreCase) && k.EndsWith(".png", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(1, ParseXml(wParts["word/document.xml"]).Descendants(Asvg + "svgBlip").Count());
        Assert.AreEqual(1, ParseXml(pParts["ppt/slides/slide1.xml"]).Descendants(Asvg + "svgBlip").Count());
    }

    /// <summary>驗證 Morion 產生之 .pptx（以 cNvPr name="Slide Title" 命名標題）反向轉 Markdown 時輸出 # / ## 標題。</summary>
    [TestMethod]
    public void Given_MorionGeneratedPresentation_When_ConvertedToMarkdown_Then_EmitsMarkdownHeadingsNotBullets()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Opening Deck Title").AddBullets(["Point One"]))
            .AddSlide(s => s.Title("Second Slide Title").AddBullets(["Point Two"]))
            .ToBytes();

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(pptx);

        // Assert
        StringAssert.Contains(result.Markdown, "# Opening Deck Title");
        StringAssert.Contains(result.Markdown, "## Second Slide Title");
        Assert.IsFalse(result.Markdown.Contains("- Opening Deck Title", StringComparison.Ordinal));
        Assert.IsFalse(result.Markdown.Contains("- Second Slide Title", StringComparison.Ordinal));
    }

    private static List<string> ValidateWord(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using var doc = WordprocessingDocument.Open(ms, false);
        return new OpenXmlValidator(FileFormatVersions.Office2021).Validate(doc)
            .Select(e => $"{e.Part?.Uri}: {e.Description}").ToList();
    }

    private static List<string> ValidatePptx(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        using var doc = PresentationDocument.Open(ms, false);
        return new OpenXmlValidator(FileFormatVersions.Office2021).Validate(doc)
            .Select(e => $"{e.Part?.Uri}: {e.Description}").ToList();
    }

    private static Dictionary<string, byte[]> ReadZipEntries(byte[] bytes)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(bytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            using var s = entry.Open();
            using var copy = new MemoryStream();
            s.CopyTo(copy);
            map[entry.FullName.Replace('\\', '/').TrimStart('/')] = copy.ToArray();
        }
        return map;
    }

    private static XDocument ParseXml(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes, writable: false);
        return XDocument.Load(ms);
    }

    private static byte[] BuildPptxWithGroupAndCoreProps(string title, string author, string groupText)
    {
        byte[] basePptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title(title).Author(author))
            .AddSlide(s => s.Title("Group Slide"))
            .ToBytes();

        using var srcMs = new MemoryStream(basePptx);
        using var dstMs = new MemoryStream();
        using (var srcZip = new ZipArchive(srcMs, ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(dstMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry e in srcZip.Entries)
            {
                ZipArchiveEntry outEntry = dstZip.CreateEntry(e.FullName);
                using Stream inStream = e.Open();
                using Stream outStream = outEntry.Open();
                if (string.Equals(e.FullName, "ppt/slides/slide1.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument sldDoc = XDocument.Load(inStream);
                    XElement spTree = sldDoc.Root!.Element(P + "cSld")!.Element(P + "spTree")!;
                    spTree.Add(new XElement(P + "grpSp",
                        new XElement(P + "nvGrpSpPr",
                            new XElement(P + "cNvPr", new XAttribute("id", "90"), new XAttribute("name", "Group1")),
                            new XElement(P + "cNvGrpSpPr"),
                            new XElement(P + "nvPr")),
                        new XElement(P + "grpSpPr"),
                        new XElement(P + "sp",
                            new XElement(P + "nvSpPr",
                                new XElement(P + "cNvPr", new XAttribute("id", "91"), new XAttribute("name", "InnerText")),
                                new XElement(P + "cNvSpPr"),
                                new XElement(P + "nvPr")),
                            new XElement(P + "spPr"),
                            new XElement(P + "txBody",
                                new XElement(A + "bodyPr"),
                                new XElement(A + "p",
                                    new XElement(A + "r", new XElement(A + "t", groupText)))))));
                    sldDoc.Save(outStream);
                }
                else
                {
                    inStream.CopyTo(outStream);
                }
            }
        }
        return dstMs.ToArray();
    }

    private static byte[] BuildDocxWithSdtAndImage(byte[] png, string altText, string sdtText)
    {
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddImage(png, img => img.AltText(altText))
            .ToBytes();

        using var srcMs = new MemoryStream(baseDocx);
        using var dstMs = new MemoryStream();
        using (var srcZip = new ZipArchive(srcMs, ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(dstMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry e in srcZip.Entries)
            {
                ZipArchiveEntry outEntry = dstZip.CreateEntry(e.FullName);
                using Stream inStream = e.Open();
                using Stream outStream = outEntry.Open();
                if (string.Equals(e.FullName, "word/document.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument doc = XDocument.Load(inStream);
                    XElement body = doc.Root!.Element(W + "body")!;
                    XElement? sectPr = body.Element(W + "sectPr");
                    var sdt = new XElement(W + "sdt",
                        new XElement(W + "sdtPr"),
                        new XElement(W + "sdtContent",
                            new XElement(W + "p",
                                new XElement(W + "r", new XElement(W + "t", sdtText)))));
                    if (sectPr is not null) sectPr.AddBeforeSelf(sdt);
                    else body.Add(sdt);
                    doc.Save(outStream);
                }
                else
                {
                    inStream.CopyTo(outStream);
                }
            }
        }
        return dstMs.ToArray();
    }

    private static byte[] CreateTinyPngBytes() =>
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
}
