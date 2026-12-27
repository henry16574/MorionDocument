using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class WordAdvancedTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private static readonly string[] Categories = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly double[] SeriesA = [120.0, 145.0, 160.0, 195.0];
    private static readonly double[] SeriesB = [90.0, 105.0, 118.0, 130.0];
    private static readonly string[] ExpectedBookmarkNames = ["sec_arch", "_2026_section", "bm_anchor"];
    private static readonly string[] ExpectedSectionOrder = ["headerReference", "footerReference", "type", "pgSz", "pgMar", "docGrid"];

    /// <summary>
    /// 測試目錄 (TOC)、書籤與交互參照 (REF/PAGEREF) 應輸出 word/settings.xml (updateFields)、TOC 樣式與零驗證錯誤。
    /// </summary>
    [TestMethod]
    public void Given_DocumentWithTocBookmarksAndCrossReferences_When_ValidatingWithOpenXmlSdk_Then_EmitsSettingsAndReturnsZeroErrors()
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("TOC & CrossRef Spec").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTableOfContents("目錄", maxLevel: 3)
            .AddHeading("1. Architecture Overview", 1, "sec_arch")
            .AddHeading("1.1 Numeric Prefix Bookmark", 2, "2026-section")
            .AddBookmark("bm_anchor", "Anchored paragraph text.")
            .AddParagraph(p => p
                .AddText("See ")
                .AddCrossReference("sec_arch", WordCrossReferenceKind.Text, "1. Architecture Overview")
                .AddText(" on page ")
                .AddCrossReference("sec_arch", WordCrossReferenceKind.PageNumber)
                .AddText(" and ")
                .AddCrossReference("2026-section", WordCrossReferenceKind.Text));

        // Act
        byte[] bytes = doc.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(xmlParts.ContainsKey("word/settings.xml"));
        Assert.AreEqual("true", xmlParts["word/settings.xml"].Root?.Element(W + "updateFields")?.Attribute(W + "val")?.Value);

        List<string> styleIds = xmlParts["word/styles.xml"].Root!
            .Elements(W + "style")
            .Select(s => s.Attribute(W + "styleId")?.Value ?? string.Empty)
            .ToList();
        CollectionAssert.Contains(styleIds, "TOCHeading");
        CollectionAssert.Contains(styleIds, "TOC1");
        CollectionAssert.Contains(styleIds, "TOC2");
        CollectionAssert.Contains(styleIds, "TOC3");
        CollectionAssert.Contains(styleIds, "Hyperlink");
        CollectionAssert.Contains(styleIds, "FootnoteText");
        CollectionAssert.Contains(styleIds, "FootnoteReference");
        CollectionAssert.Contains(styleIds, "CommentText");
        CollectionAssert.Contains(styleIds, "CommentReference");

        List<XElement> bookmarkStarts = xmlParts["word/document.xml"].Descendants(W + "bookmarkStart").ToList();
        List<XElement> bookmarkEnds = xmlParts["word/document.xml"].Descendants(W + "bookmarkEnd").ToList();
        Assert.AreEqual(3, bookmarkStarts.Count);
        Assert.AreEqual(3, bookmarkEnds.Count);
        CollectionAssert.AreEqual(
            ExpectedBookmarkNames,
            bookmarkStarts.Select(b => b.Attribute(W + "name")?.Value).ToArray());
        Assert.AreEqual(3, bookmarkStarts.Select(b => b.Attribute(W + "id")?.Value).Distinct().Count());

        string allInstr = string.Concat(xmlParts["word/document.xml"].Descendants(W + "instrText").Select(x => x.Value));
        StringAssert.Contains(allInstr, "TOC \\o \"1-3\" \\h \\z \\u");
        StringAssert.Contains(allInstr, "REF sec_arch \\h");
        StringAssert.Contains(allInstr, "PAGEREF sec_arch \\h");
        StringAssert.Contains(allInstr, "REF _2026_section \\h");
    }

    /// <summary>
    /// 測試外部超連結、內部書籤連結、註腳 (footnotes.xml) 與批註 (comments.xml) 應產生完整關係與零驗證錯誤。
    /// </summary>
    [TestMethod]
    public void Given_ParagraphWithLinksFootnotesAndComments_When_ValidatingWithOpenXmlSdk_Then_EmitsValidPartsAndZeroErrors()
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddHeading("Target Section", 1, "target_sec")
            .AddParagraph(p => p
                .AddText("Visit ")
                .AddHyperlink("Morion Portal", "https://example.com/morion")
                .AddText(" or jump to ")
                .AddInternalLink("Target Section", "target_sec")
                .AddText(". Key metric")
                .AddFootnote("Measured under deterministic conditions.")
                .AddText(" and ")
                .AddComment("reviewed phrase", "Verified by architecture team.", "Alice Lin", dateUtc: OoxmlTestFixtures.FixedUtc)
                .AddText(" plus ")
                .AddComment("default date anchor", "Uses document modified timestamp.")
                .AddFootnote("Second footnote entry."));

        // Act
        byte[] bytes = doc.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(xmlParts.ContainsKey("word/footnotes.xml"));
        Assert.IsTrue(xmlParts.ContainsKey("word/comments.xml"));

        List<XElement> footnotes = xmlParts["word/footnotes.xml"].Root!.Elements(W + "footnote").ToList();
        Assert.AreEqual(4, footnotes.Count);
        Assert.AreEqual("separator", footnotes[0].Attribute(W + "type")?.Value);
        Assert.AreEqual("-1", footnotes[0].Attribute(W + "id")?.Value);
        Assert.AreEqual("continuationSeparator", footnotes[1].Attribute(W + "type")?.Value);
        Assert.AreEqual("0", footnotes[1].Attribute(W + "id")?.Value);
        Assert.AreEqual("1", footnotes[2].Attribute(W + "id")?.Value);
        Assert.AreEqual("2", footnotes[3].Attribute(W + "id")?.Value);

        List<XElement> comments = xmlParts["word/comments.xml"].Root!.Elements(W + "comment").ToList();
        Assert.AreEqual(2, comments.Count);
        Assert.AreEqual("Alice Lin", comments[0].Attribute(W + "author")?.Value);
        Assert.AreEqual("AL", comments[0].Attribute(W + "initials")?.Value);
        Assert.AreEqual("2026-06-01T12:00:00Z", comments[0].Attribute(W + "date")?.Value);
        Assert.AreEqual("Morion AIVA", comments[1].Attribute(W + "author")?.Value);
        Assert.AreEqual("2026-06-01T12:00:00Z", comments[1].Attribute(W + "date")?.Value);

        List<XElement> hyperlinks = xmlParts["word/document.xml"].Descendants(W + "hyperlink").ToList();
        Assert.AreEqual(2, hyperlinks.Count);
        Assert.IsNotNull(hyperlinks[0].Attribute(R + "id"));
        Assert.AreEqual("target_sec", hyperlinks[1].Attribute(W + "anchor")?.Value);

        XElement? extRel = xmlParts["word/_rels/document.xml.rels"].Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship"
                              && (string?)e.Attribute("Target") == "https://example.com/morion");
        Assert.IsNotNull(extRel);
        Assert.AreEqual("External", extRel.Attribute("TargetMode")?.Value);
    }

    /// <summary>
    /// 測試多區段版面切換（直向 A4 切換為橫向 Letter）應依嚴格 XSD 子元素順序輸出區段分節與正確表格寬度。
    /// </summary>
    [TestMethod]
    [DataRow(WordSectionBreakType.NextPage, "nextPage")]
    [DataRow(WordSectionBreakType.Continuous, "continuous")]
    [DataRow(WordSectionBreakType.EvenPage, "evenPage")]
    [DataRow(WordSectionBreakType.OddPage, "oddPage")]
    public void Given_MultiSectionWordDocument_When_ValidatingWithOpenXmlSdk_Then_EmitsOrderedSectPrAndZeroErrors(
        WordSectionBreakType breakType,
        string expectedXmlVal)
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .WithPageSetup(p => p.A4().Portrait().MarginsInches(1.0))
            .WithHeader("Sectioned Report")
            .WithFooter("Page {PAGE}", TextAlignment.Right)
            .AddHeading("Portrait Section", 1)
            .AddTable(t => t.WidthPercent(100).AddHeaderRow("A", "B").AddRow("1", "2"))
            .AddSectionBreak(next => next.Letter().Landscape().MarginsInches(0.5), breakType)
            .AddHeading("Landscape Section", 1)
            .AddTable(t => t.WidthPercent(100).AddHeaderRow("C", "D").AddRow("3", "4"));

        // Act
        byte[] bytes = doc.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));

        List<XElement> sectPrs = xmlParts["word/document.xml"].Descendants(W + "sectPr").ToList();
        Assert.AreEqual(2, sectPrs.Count);
        Assert.AreEqual(expectedXmlVal, sectPrs[0].Element(W + "type")?.Attribute(W + "val")?.Value);
        Assert.IsNull(sectPrs[1].Element(W + "type"));
        Assert.AreEqual("landscape", sectPrs[1].Element(W + "pgSz")?.Attribute(W + "orient")?.Value);

        List<string> firstOrder = sectPrs[0].Elements().Select(e => e.Name.LocalName).ToList();
        CollectionAssert.AreEqual(ExpectedSectionOrder, firstOrder);

        List<int> tableWidths = xmlParts["word/document.xml"].Descendants(W + "tblW")
            .Select(e => int.Parse(e.Attribute(W + "w")!.Value, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();
        Assert.AreEqual(2, tableWidths.Count);
        Assert.IsTrue(tableWidths[0] < tableWidths[1]);
    }

    /// <summary>
    /// 測試 Word 內嵌原生圖表（Column、Line、Pie）應輸出 chartN.xml 並通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    [DataRow(ChartType.Column)]
    [DataRow(ChartType.Line)]
    [DataRow(ChartType.Pie)]
    public void Given_WordDocumentWithChart_When_ValidatingWithOpenXmlSdk_Then_EmitsChartPartAndZeroErrors(ChartType chartType)
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .AddHeading("Chart Section", 1)
            .AddChart(c =>
            {
                c.Type(chartType)
                 .Title($"Quarterly ({chartType})")
                 .Categories(Categories)
                 .AddSeries("Revenue", SeriesA);
                if (chartType != ChartType.Pie)
                {
                    c.AddSeries("Cost", SeriesB);
                }
            }, widthInches: 5.8, heightInches: 3.4, align: TextAlignment.Center, caption: "Figure 1: Quarterly Metrics");

        // Act
        byte[] bytes = doc.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(xmlParts.ContainsKey("word/charts/chart1.xml"));
        Assert.AreEqual(1, xmlParts["word/document.xml"].Descendants(C + "chart").Count());
    }

    /// <summary>
    /// 測試整合所有 Word 進階功能之綜合文件應同時通過 MorionDocument.Validate 與 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_CombinedAdvancedWordDocument_When_ValidatingBothValidators_Then_ZeroErrors()
    {
        // Arrange
        var doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Full Advanced Report").Author("Morion AIVA").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithPageSetup(p => p.A4().Portrait().MarginsCm(2.0))
            .AddTitle("Executive Report")
            .AddTableOfContents()
            .AddHeading("1. Summary", 1, "sec_summary")
            .AddParagraph(p => p
                .AddText("Key reference ")
                .AddCrossReference("sec_chart", WordCrossReferenceKind.Text, "2. Analytics")
                .AddText(" (p.")
                .AddCrossReference("sec_chart", WordCrossReferenceKind.PageNumber)
                .AddText("), ")
                .AddHyperlink("Spec Link", "https://example.com/spec")
                .AddText(", ")
                .AddInternalLink("Jump to Chart", "sec_chart")
                .AddFootnote("Data frozen for deterministic suite.")
                .AddText(" and ")
                .AddComment("audited value", "Confirmed.", "QA Bot"))
            .AddChart(c => c.Type(ChartType.Column).Title("Trend").Categories(Categories).AddSeries("Sales", SeriesA))
            .AddSectionBreak(next => next.A4().Landscape().MarginsCm(1.5), WordSectionBreakType.NextPage)
            .AddHeading("2. Analytics", 1, "sec_chart")
            .AddChart(c => c.Type(ChartType.Doughnut).Title("Share").Categories(Categories).AddSeries("Share", SeriesB));

        // Act
        byte[] bytes = doc.ToBytes();
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);
        Dictionary<string, XDocument> xmlParts = ReadAllXmlParts(bytes);

        // Assert
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(xmlParts.ContainsKey("word/charts/chart1.xml"));
        Assert.IsTrue(xmlParts.ContainsKey("word/charts/chart2.xml"));
    }

    private static Dictionary<string, XDocument> ReadAllXmlParts(byte[] packageBytes)
    {
        var result = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(packageBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
            {
                using Stream s = entry.Open();
                result[entry.FullName.Replace('\\', '/')] = OoxmlXmlSecurity.LoadSecureXDocument(s);
            }
        }

        return result;
    }
}
