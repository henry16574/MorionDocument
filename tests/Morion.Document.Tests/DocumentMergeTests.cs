using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Merge;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class DocumentMergeTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly string[] Categories = ["Q1", "Q2", "Q3"];
    private static readonly double[] Series1 = [10.0, 20.0, 30.0];
    private static readonly double[] Series2 = [15.0, 25.0, 35.0];
    private static readonly string[] ExpectedMergedSheets = ["Summary", "Summary_2", "Details"];
    private static readonly string[] ExpectedTwoIds = ["1", "2"];

    /// <summary>
    /// 測試空輸入集合於 WordDocumentMerger、PresentationMerger 與 WorkbookMerger 時應擲出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_EmptyInputSequence_When_MergingAnyFormat_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[][] emptyBytes = Array.Empty<byte[]>();

        // Act & Assert
        Assert.ThrowsException<ArgumentException>(() => WordDocumentMerger.Merge(emptyBytes));
        Assert.ThrowsException<ArgumentException>(() => PresentationMerger.Merge(emptyBytes));
        Assert.ThrowsException<ArgumentException>(() => WorkbookMerger.Merge(emptyBytes));
    }

    /// <summary>
    /// 測試單一文件傳入各合併器時應回傳可通過驗證的標準副本。
    /// </summary>
    [TestMethod]
    public void Given_SingleDocumentPerFormat_When_Merged_Then_ReturnsValidCanonicalCopy()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Solo Word")
            .ToBytes();
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Solo Slide"))
            .ToBytes();
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Solo", ws => ws.Cell("A1", c => c.Text("Solo Cell")))
            .ToBytes();

        // Act
        byte[] mergedDocx = WordDocumentMerger.Merge(new[] { docx });
        byte[] mergedPptx = PresentationMerger.Merge(new[] { pptx });
        byte[] mergedXlsx = WorkbookMerger.Merge(new[] { xlsx });

        // Assert
        AssertValidPackage(mergedDocx, OoxmlDocumentKind.Word);
        AssertValidPackage(mergedPptx, OoxmlDocumentKind.Presentation);
        AssertValidPackage(mergedXlsx, OoxmlDocumentKind.Spreadsheet);
        StringAssert.Contains(ExtractText(mergedDocx), "Solo Word");
        StringAssert.Contains(ExtractText(mergedPptx), "Solo Slide");
        StringAssert.Contains(ExtractText(mergedXlsx), "Solo Cell");
    }

    /// <summary>
    /// 測試合併三份包含圖片、圖表、註腳、批註、書籤、超連結、編號清單與區段頁首頁尾的 Word 文件應正確重編 ID 且零驗證錯誤。
    /// </summary>
    [TestMethod]
    public void Given_ThreeRichWordDocuments_When_Merged_Then_RemapsIdsPreservesContentAndValidatesZeroErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        byte[] jpg = OoxmlTestFixtures.CreateMinimalJpegHeader(64, 48);
        byte[] gif = OoxmlTestFixtures.CreateMinimalGif(24, 18);

        byte[] doc1 = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Doc 1").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Header One")
            .WithFooter("Footer One", includePageNumbers: true)
            .AddHeading("Alpha Section", 1, "sec_one")
            .AddParagraph(p => p
                .AddText("Doc1 text ")
                .AddHyperlink("Portal 1", "https://example.com/one")
                .AddFootnote("First footnote")
                .AddComment("anchor1", "First comment", "Alice", dateUtc: OoxmlTestFixtures.FixedUtc))
            .AddBulletList("Bullet A", "Bullet B")
            .AddImage(png, img => img.WidthInches(1.5))
            .AddChart(c => c.Type(ChartType.Column).Title("Chart 1").Categories(Categories).AddSeries("S1", Series1))
            .ToBytes();

        byte[] doc2 = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Doc 2").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Header Two")
            .WithFooter("Footer Two")
            .AddHeading("Beta Section", 1, "sec_two")
            .AddSectionBreak(ps => ps.Landscape(), WordSectionBreakType.NextPage)
            .AddParagraph(p => p
                .AddText("Doc2 text ")
                .AddHyperlink("Portal 2", "https://example.com/two")
                .AddFootnote("Second footnote")
                .AddComment("anchor2", "Second comment", "Bob", dateUtc: OoxmlTestFixtures.FixedUtc))
            .AddNumberedList("Step 1", "Step 2")
            .AddImage(jpg, img => img.WidthInches(2.0))
            .AddChart(c => c.Type(ChartType.Line).Title("Chart 2").Categories(Categories).AddSeries("S2", Series2))
            .ToBytes();

        byte[] doc3 = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Doc 3").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddBookmark("bm_three", "Gamma Bookmark")
            .AddParagraph(p => p.AddInternalLink("Jump Gamma", "bm_three"))
            .AddTable(t => t.AddHeaderRow("Col1", "Col2").AddRow("V1", "V2"))
            .AddImage(gif, img => img.WidthInches(1.2))
            .ToBytes();

        // Act
        byte[] merged = WordDocumentMerger.Merge(new[] { doc1, doc2, doc3 });
        Dictionary<string, XDocument> parts = ReadAllXmlParts(merged);

        // Assert
        AssertValidPackage(merged, OoxmlDocumentKind.Word);
        string text = ExtractText(merged);
        StringAssert.Contains(text, "Doc1 text");
        StringAssert.Contains(text, "Doc2 text");
        StringAssert.Contains(text, "Gamma Bookmark");

        string footnotesText = parts["word/footnotes.xml"].ToString();
        StringAssert.Contains(footnotesText, "First footnote");
        StringAssert.Contains(footnotesText, "Second footnote");

        string commentsText = parts["word/comments.xml"].ToString();
        StringAssert.Contains(commentsText, "First comment");
        StringAssert.Contains(commentsText, "Second comment");

        XDocument mainDoc = parts["word/document.xml"];
        List<string> docPrIds = mainDoc.Descendants(Wp + "docPr")
            .Select(e => e.Attribute("id")?.Value ?? string.Empty)
            .ToList();
        Assert.AreEqual(5, docPrIds.Count);
        Assert.AreEqual(docPrIds.Count, docPrIds.Distinct().Count());

        List<string> bmIds = mainDoc.Descendants(W + "bookmarkStart")
            .Select(e => e.Attribute(W + "id")?.Value ?? string.Empty)
            .ToList();
        Assert.AreEqual(3, bmIds.Count);
        Assert.AreEqual(3, bmIds.Distinct().Count());

        List<string> fnRefs = mainDoc.Descendants(W + "footnoteReference")
            .Select(e => e.Attribute(W + "id")?.Value ?? string.Empty)
            .ToList();
        CollectionAssert.AreEqual(ExpectedTwoIds, fnRefs);

        List<string> cmRefs = mainDoc.Descendants(W + "commentReference")
            .Select(e => e.Attribute(W + "id")?.Value ?? string.Empty)
            .ToList();
        CollectionAssert.AreEqual(ExpectedTwoIds, cmRefs);

        int pageBreaks = mainDoc.Descendants(W + "br")
            .Count(e => string.Equals((string?)e.Attribute(W + "type"), "page", StringComparison.Ordinal));
        Assert.IsTrue(pageBreaks >= 2);
    }

    /// <summary>
    /// 測試 WordDocumentMerger 關閉文件間分頁符號、使用 Stream 多載與 MergeToFile 時應正確運作並產出合法檔案。
    /// </summary>
    [TestMethod]
    public void Given_TwoWordDocuments_When_MergedWithoutPageBreakViaStreamAndFiles_Then_ValidatesZeroErrors()
    {
        // Arrange
        byte[] d1 = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Part Alpha")
            .ToBytes();
        byte[] d2 = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddParagraph("Part Beta")
            .ToBytes();

        var noBreakOptions = new WordMergeOptions { InsertPageBreakBetweenDocuments = false };

        // Act
        using var s1 = new MemoryStream(d1);
        using var s2 = new MemoryStream(d2);
        byte[] streamMerged = WordDocumentMerger.Merge(new Stream[] { s1, s2 }, noBreakOptions);

        string tempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentMergeTests_Word");
        Directory.CreateDirectory(tempDir);
        try
        {
            string p1 = Path.Combine(tempDir, "in1.docx");
            string p2 = Path.Combine(tempDir, "in2.docx");
            string outPath = Path.Combine(tempDir, "merged.docx");
            File.WriteAllBytes(p1, d1);
            File.WriteAllBytes(p2, d2);
            WordDocumentMerger.MergeToFile(new[] { p1, p2 }, outPath, noBreakOptions);

            byte[] fileMerged = File.ReadAllBytes(outPath);

            // Assert
            AssertValidPackage(streamMerged, OoxmlDocumentKind.Word);
            AssertValidPackage(fileMerged, OoxmlDocumentKind.Word);
            XDocument docXml = ReadAllXmlParts(streamMerged)["word/document.xml"];
            Assert.AreEqual(0, docXml.Descendants(W + "br").Count());
            StringAssert.Contains(ExtractText(fileMerged), "Part Alpha");
            StringAssert.Contains(ExtractText(fileMerged), "Part Beta");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 測試合併三份包含圖片、圖表、超連結、轉場與演講者備忘稿的簡報應建立獨立 theme2 與 notesMaster1 且通過 Office 2021 驗證。
    /// </summary>
    [TestMethod]
    public void Given_ThreeRichPresentations_When_Merged_Then_PreservesSlidesNotesMediaChartsAndValidatesZeroErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        byte[] jpg = OoxmlTestFixtures.CreateMinimalJpegHeader(64, 48);

        byte[] deck1 = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Deck 1").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddTitleSlide(s => s.Title("Cover Deck 1").Subtitle("Intro"))
            .AddSlide(s => s.Title("Deck 1 Content").AddImage(png, 1.0, 1.5, 3.0, 2.0))
            .ToBytes();

        byte[] deck2 = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Deck 2").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Deck 2 Chart & Image")
                .AddImage(jpg, 0.8, 1.5, 3.0, 2.0)
                .AddChart(c => c.Type(ChartType.Bar).Title("Deck 2 Chart").Categories(Categories).AddSeries("Rev", Series1), 4.2, 1.5, 6.0, 4.0)
                .WithSpeakerNotes("Speaker note for slide 3")
                .WithTransition(SlideTransitionKind.Fade, SlideTransitionSpeed.Slow))
            .ToBytes();

        byte[] deck3 = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Deck 3").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s
                .Title("Deck 3 Links")
                .AddTextBox("Visit Portal", 1.0, 1.8, 4.0, 0.6, tb => tb.Hyperlink("https://example.com/ppt"))
                .WithSpeakerNotes("Speaker note for slide 4")
                .WithTransition(SlideTransitionKind.Push))
            .ToBytes();

        // Act
        byte[] merged = PresentationMerger.Merge(new[] { deck1, deck2, deck3 });
        Dictionary<string, XDocument> parts = ReadAllXmlParts(merged);

        // Assert
        AssertValidPackage(merged, OoxmlDocumentKind.Presentation);
        List<XElement> sldIds = parts["ppt/presentation.xml"].Descendants(P + "sldId").ToList();
        Assert.AreEqual(4, sldIds.Count);
        Assert.AreEqual(4, sldIds.Select(e => e.Attribute("id")?.Value).Distinct().Count());
        Assert.IsTrue(sldIds.All(e => uint.Parse(e.Attribute("id")!.Value, CultureInfo.InvariantCulture) >= 256));

        Assert.IsTrue(parts.ContainsKey("ppt/notesMasters/notesMaster1.xml"));
        Assert.IsTrue(parts.ContainsKey("ppt/theme/theme2.xml"));
        StringAssert.Contains(parts["ppt/notesMasters/_rels/notesMaster1.xml.rels"].ToString(), "../theme/theme2.xml");

        Assert.IsTrue(parts.ContainsKey("ppt/notesSlides/notesSlide1.xml"));
        Assert.IsTrue(parts.ContainsKey("ppt/notesSlides/notesSlide2.xml"));
        StringAssert.Contains(parts["ppt/notesSlides/notesSlide1.xml"].ToString(), "Speaker note for slide 3");
        StringAssert.Contains(parts["ppt/notesSlides/notesSlide2.xml"].ToString(), "Speaker note for slide 4");
        Assert.IsNotNull(parts["ppt/slides/slide3.xml"].Root?.Element(P + "transition"));
        Assert.IsNotNull(parts["ppt/slides/slide4.xml"].Root?.Element(P + "transition"));
    }

    /// <summary>
    /// 測試 PresentationMerger 關閉 KeepSlideTransitions 與 IncludeSpeakerNotes，並驗證 Stream 與 MergeToFile 多載。
    /// </summary>
    [TestMethod]
    public void Given_TwoPresentationsWithTransitionsAndNotes_When_MergedWithOptionsDisabled_Then_StripsTransitionsAndNotes()
    {
        // Arrange
        byte[] p1 = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Slide A").WithTransition(SlideTransitionKind.Fade))
            .ToBytes();
        byte[] p2 = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Slide B").WithTransition(SlideTransitionKind.Wipe).WithSpeakerNotes("Hidden note"))
            .ToBytes();

        var options = new PresentationMergeOptions
        {
            KeepSlideTransitions = false,
            IncludeSpeakerNotes = false
        };

        // Act
        using var s1 = new MemoryStream(p1);
        using var s2 = new MemoryStream(p2);
        byte[] streamMerged = PresentationMerger.Merge(new Stream[] { s1, s2 }, options);

        string tempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentMergeTests_Pptx");
        Directory.CreateDirectory(tempDir);
        try
        {
            string f1 = Path.Combine(tempDir, "d1.pptx");
            string f2 = Path.Combine(tempDir, "d2.pptx");
            string outPath = Path.Combine(tempDir, "merged.pptx");
            File.WriteAllBytes(f1, p1);
            File.WriteAllBytes(f2, p2);
            PresentationMerger.MergeToFile(new[] { f1, f2 }, outPath, options);
            byte[] fileMerged = File.ReadAllBytes(outPath);

            // Assert
            AssertValidPackage(streamMerged, OoxmlDocumentKind.Presentation);
            AssertValidPackage(fileMerged, OoxmlDocumentKind.Presentation);
            Dictionary<string, XDocument> parts = ReadAllXmlParts(streamMerged);
            Assert.IsFalse(parts.Keys.Any(k => k.StartsWith("ppt/notesSlides/", StringComparison.OrdinalIgnoreCase)));
            Assert.IsNull(parts["ppt/slides/slide1.xml"].Root?.Element(P + "transition"));
            Assert.IsNull(parts["ppt/slides/slide2.xml"].Root?.Element(P + "transition"));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// 測試合併三份包含共享字串、自訂樣式、圖片、圖表、超連結、條件格式與衝突表格/工作表名稱的活頁簿應通過 Office 2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_ThreeRichWorkbooks_When_Merged_Then_DeduplicatesNamesRemapsStylesStringsAndValidatesZeroErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(24, 24);
        byte[] jpg = OoxmlTestFixtures.CreateMinimalJpegHeader(48, 36);

        byte[] wb1 = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("WB 1").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Summary", ws => ws
                .AddHeaderRow("Item", "Amount")
                .Cell("A2", c => c.Text("SharedLabel").Bold())
                .Cell("B2", c => c.Number(100.5).NumberFormat("#,##0.00"))
                .Cell("B3", c => c.Formula("=B2*2"))
                .AddExcelTable("SalesTable", "A1:B2")
                .AddImage(png, 4, 2))
            .ToBytes();

        byte[] wb2 = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("WB 2").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Summary", ws => ws
                .AddHeaderRow("Region", "Revenue")
                .Cell("A2", c => c.Text("SharedLabel").Fill(DocumentFluentPalette.BrandPrimaryTint))
                .Cell("A3", c => c.Text("EMEA Region").Italic().FontColor(DocumentFluentPalette.BrandPrimary))
                .Cell("B2", c => c.Number(2500.75).NumberFormat("$#,##0.00"))
                .AddExcelTable("SalesTable", "A1:B3")
                .AddHyperlink("C2", "https://example.com/wb2", "Report Link")
                .AddChart(c => c.Type(ChartType.Pie).Title("WB2 Pie").Categories(Categories).AddSeries("Mix", Series2), "D2", "I12"))
            .ToBytes();

        byte[] wb3 = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("WB 3").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Details", ws => ws
                .AddHeaderRow("Metric", "Score")
                .Cell("A2", c => c.Text("Latency"))
                .Cell("B2", c => c.Number(92).Border(SpreadsheetBorderStyle.Thin))
                .AddConditionalFormatting("B2:B2", cf => cf.WhenCellValue(
                    ConditionalOperator.GreaterThan,
                    "80",
                    fillHex: DocumentFluentPalette.SemanticSuccessTint,
                    fontColorHex: DocumentFluentPalette.SemanticSuccess,
                    bold: true))
                .AddImage(jpg, 4, 2))
            .ToBytes();

        // Act
        byte[] merged = WorkbookMerger.Merge(new[] { wb1, wb2, wb3 });
        Dictionary<string, XDocument> parts = ReadAllXmlParts(merged);

        // Assert
        AssertValidPackage(merged, OoxmlDocumentKind.Spreadsheet);
        List<string> sheetNames = parts["xl/workbook.xml"]
            .Descendants(S + "sheet")
            .Select(e => e.Attribute("name")?.Value ?? string.Empty)
            .ToList();
        CollectionAssert.AreEqual(ExpectedMergedSheets, sheetNames);

        Assert.AreEqual("1", parts["xl/workbook.xml"].Root?.Element(S + "calcPr")?.Attribute("fullCalcOnLoad")?.Value);

        int selectedTabs = parts.Where(k => k.Key.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase))
            .Sum(k => k.Value.Descendants(S + "sheetView").Count(sv => sv.Attribute("tabSelected") is not null));
        Assert.AreEqual(1, selectedTabs);

        List<XElement> tables = parts.Where(k => k.Key.StartsWith("xl/tables/table", StringComparison.OrdinalIgnoreCase))
            .Select(k => k.Value.Root!)
            .ToList();
        Assert.AreEqual(2, tables.Count);
        Assert.AreEqual(2, tables.Select(t => t.Attribute("id")?.Value).Distinct().Count());
        Assert.AreEqual(2, tables.Select(t => t.Attribute("name")?.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        string sstText = parts["xl/sharedStrings.xml"].ToString();
        StringAssert.Contains(sstText, "SharedLabel");
        StringAssert.Contains(sstText, "EMEA Region");
        StringAssert.Contains(sstText, "Latency");
    }

    /// <summary>
    /// 測試 WorkbookMerger 在禁用工作表名稱去重時遇到重複名稱應擲出 InvalidOperationException，並驗證 Stream 與 MergeToFile 多載。
    /// </summary>
    [TestMethod]
    public void Given_DuplicateSheetName_When_DeduplicateDisabled_Then_ThrowsAndStreamFileOverloadsWorkWhenDistinct()
    {
        // Arrange
        byte[] wb1 = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Data", ws => ws.Cell("A1", c => c.Text("One")))
            .ToBytes();
        byte[] wb2Dup = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Data", ws => ws.Cell("A1", c => c.Text("Two")))
            .ToBytes();
        byte[] wb2Distinct = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("DataTwo", ws => ws.Cell("A1", c => c.Text("Two")))
            .ToBytes();

        var strictOpts = new WorkbookMergeOptions { DeduplicateSheetNames = false, EnableFullCalcOnLoad = true };

        // Act & Assert
        Assert.ThrowsException<InvalidOperationException>(() =>
            WorkbookMerger.Merge(new[] { wb1, wb2Dup }, strictOpts));

        using var s1 = new MemoryStream(wb1);
        using var s2 = new MemoryStream(wb2Distinct);
        byte[] streamMerged = WorkbookMerger.Merge(new Stream[] { s1, s2 }, strictOpts);
        AssertValidPackage(streamMerged, OoxmlDocumentKind.Spreadsheet);

        string tempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentMergeTests_Xlsx");
        Directory.CreateDirectory(tempDir);
        try
        {
            string f1 = Path.Combine(tempDir, "w1.xlsx");
            string f2 = Path.Combine(tempDir, "w2.xlsx");
            string outPath = Path.Combine(tempDir, "merged.xlsx");
            File.WriteAllBytes(f1, wb1);
            File.WriteAllBytes(f2, wb2Distinct);
            WorkbookMerger.MergeToFile(new[] { f1, f2 }, outPath, strictOpts);
            AssertValidPackage(File.ReadAllBytes(outPath), OoxmlDocumentKind.Spreadsheet);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void AssertValidPackage(byte[] bytes, OoxmlDocumentKind expectedKind)
    {
        using var ms = new MemoryStream(bytes);
        OoxmlValidationReport morionReport = MorionDocument.Validate(ms, expectedKind);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, expectedKind);
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    private static string ExtractText(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        return MorionDocument.ExtractText(ms);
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
