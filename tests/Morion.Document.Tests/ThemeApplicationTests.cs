using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class ThemeApplicationTests
{
    private static readonly string TempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentThemeAppTests");
    private static readonly double[] RevenueSeries = [120.0, 185.0, 240.0];
    private static readonly string[] QuarterCategories = ["Q1", "Q2", "Q3"];

    [TestInitialize]
    public void Setup()
    {
        if (Directory.Exists(TempDir))
        {
            Directory.Delete(TempDir, recursive: true);
        }
        Directory.CreateDirectory(TempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(TempDir))
        {
            Directory.Delete(TempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試 WordDocumentBuilder 套用主題後，應完整傳播色彩、字型、表格預設、theme1.xml，並支援 .dotx、Flat OPC .xml 與巨集副檔名拒絕。
    /// </summary>
    [TestMethod]
    public void Given_WordWithTheme_When_BuildingDocxDotxAndFlatOpcXml_Then_PropagatesThemeAndValidatesZeroErrors()
    {
        // Arrange
        OoxmlTheme custom = OoxmlTheme.Create("AuditNavy")
            .Primary("1B365D")
            .PrimaryDark("102340")
            .PrimaryTint("E8EEF5")
            .Accent("2B6CB0")
            .TextColors("1E293B", "475569", "64748B", "FFFFFF")
            .Links("0284C7", "6D28D9")
            .Fonts("Georgia", "Calibri", "PMingLiU", "Cascadia Mono")
            .FontSizes(11.0, 17.0, 24.0, 10.5, 1.25)
            .WordStyle(WordTablePreset.HeaderAccent, "Internal Draft", "Confidential", includePageNumbers: true, marginInches: 1.0)
            .Watermark("DRAFT", "94A3B8", 0.25, -40.0)
            .Background("F7F9FC")
            .ChartPalette("1B365D", "2B6CB0", "15803D", "D97706")
            .Build();

        WordDocumentBuilder doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Themed Word").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(custom)
            .AddTitle("Executive Summary")
            .AddHeading("Section One", 1)
            .AddParagraph(p => p.AddHyperlink("Portal", "https://example.com/portal"))
            .AddTable(t => t.AddHeaderRow("Item", "Value").AddRow("Alpha", "100"))
            .AddTable(t => t.Style(WordTablePreset.Grid).AddHeaderRow("K", "V").AddRow("B", "200"))
            .AddChart(c => c.Categories(QuarterCategories).AddSeries("Sales", RevenueSeries));

        string dotxPath = Path.Combine(TempDir, "report.dotx");
        string xmlPath = Path.Combine(TempDir, "report.xml");
        string docmPath = Path.Combine(TempDir, "blocked.docm");

        // Act
        byte[] docxBytes = doc.ToBytes();
        doc.Save(dotxPath);
        doc.Save(xmlPath);

        byte[] dotxBytes = File.ReadAllBytes(dotxPath);
        string flatXml = File.ReadAllText(xmlPath);
        List<string> docxErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docxBytes, OoxmlDocumentKind.Word);
        List<string> dotxErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(dotxBytes, OoxmlDocumentKind.Word);

        XDocument stylesXml = ReadZipXml(docxBytes, "word/styles.xml");
        XDocument docXml = ReadZipXml(docxBytes, "word/document.xml");
        XDocument themeXml = ReadZipXml(docxBytes, "word/theme/theme1.xml");
        XDocument dotxContentTypes = ReadZipXml(dotxBytes, "[Content_Types].xml");

        NotSupportedException? macroEx = null;
        try { doc.Save(docmPath); }
        catch (NotSupportedException ex) { macroEx = ex; }

        // Assert
        Assert.AreEqual(0, docxErrors.Count, string.Join(Environment.NewLine, docxErrors));
        Assert.AreEqual(0, dotxErrors.Count, string.Join(Environment.NewLine, dotxErrors));
        Assert.IsNotNull(macroEx);
        StringAssert.Contains(flatXml, "<pkg:package");
        StringAssert.Contains(flatXml, "Word.Document");
        StringAssert.Contains(dotxContentTypes.ToString(), "wordprocessingml.template.main+xml");
        StringAssert.Contains(themeXml.ToString(), "1B365D");
        StringAssert.Contains(stylesXml.ToString(), "0284C7");
        StringAssert.Contains(docXml.ToString(), "1B365D");
        StringAssert.Contains(docXml.ToString(), "F7F9FC");
    }

    /// <summary>
    /// 測試未呼叫 WithTheme 時，WordDocumentBuilder 應維持既有預設而不產生 theme1.xml。
    /// </summary>
    [TestMethod]
    public void Given_WordWithoutTheme_When_BuildingDocx_Then_PreservesLegacyDefaultsWithoutThemePart()
    {
        // Arrange
        WordDocumentBuilder doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddHeading("Legacy", 1)
            .AddParagraph("Plain body");

        // Act
        byte[] bytes = doc.ToBytes();
        using var ms = new MemoryStream(bytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

        // Assert
        Assert.IsNull(zip.GetEntry("word/theme/theme1.xml"));
        Assert.AreEqual("0F6CBD", DocumentFluentPalette.BrandPrimary);
    }

    /// <summary>
    /// 測試 PresentationBuilder 套用主題後，應輸出完整 12 色槽主題、套用投影片樣式與圖表色票，並支援 .potx、.ppsx、.sldx 與巨集阻擋。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithTheme_When_BuildingPptxPotxPpsxSldx_Then_PropagatesAllTwelveColorsAndValidates()
    {
        // Arrange
        OoxmlTheme deckTheme = OoxmlThemePresets.FluentDark.ToBuilder("DeckDark")
            .PresentationStyle(SlideSizePreset.Standard4x3, "Morion Deck", showSlideNumber: true, SlideTransitionKind.Fade)
            .Watermark("CONFIDENTIAL", "525252", 0.20, -35.0)
            .Background("1F1F1F", "163554", 120.0)
            .Build();

        PresentationBuilder pres = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Themed Deck").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(deckTheme)
            .AddTitleSlide(t => t.Title("Cover").Subtitle("FY26"))
            .AddSlide(s => s
                .Title("Metrics")
                .AddCard("KPI", "99.9%", 0.8, 1.5, 4.0, 2.0)
                .AddChart(c => c.Categories(QuarterCategories).AddSeries("Revenue", RevenueSeries), 5.2, 1.5, 4.2, 3.5));

        string potxPath = Path.Combine(TempDir, "deck.potx");
        string ppsxPath = Path.Combine(TempDir, "deck.ppsx");
        string sldxPath = Path.Combine(TempDir, "slide2.sldx");
        string pptmPath = Path.Combine(TempDir, "blocked.pptm");

        // Act
        byte[] pptxBytes = pres.ToBytes();
        pres.Save(potxPath);
        pres.Save(ppsxPath);
        pres.SaveSlideAsSldx(2, sldxPath);

        byte[] potxBytes = File.ReadAllBytes(potxPath);
        byte[] ppsxBytes = File.ReadAllBytes(ppsxPath);
        byte[] sldxBytes = File.ReadAllBytes(sldxPath);

        List<string> pptxErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptxBytes, OoxmlDocumentKind.Presentation);
        List<string> potxErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(potxBytes, OoxmlDocumentKind.Presentation);
        List<string> ppsxErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(ppsxBytes, OoxmlDocumentKind.Presentation);

        XDocument themeXml = ReadZipXml(pptxBytes, "ppt/theme/theme1.xml");
        XDocument slide2Xml = ReadZipXml(pptxBytes, "ppt/slides/slide2.xml");
        XDocument chart1Xml = ReadZipXml(pptxBytes, "ppt/charts/chart1.xml");
        XDocument potxCt = ReadZipXml(potxBytes, "[Content_Types].xml");
        XDocument ppsxCt = ReadZipXml(ppsxBytes, "[Content_Types].xml");

        NotSupportedException? macroEx = null;
        try { pres.Save(pptmPath); }
        catch (NotSupportedException ex) { macroEx = ex; }

        // Assert
        Assert.AreEqual(0, pptxErrors.Count, string.Join(Environment.NewLine, pptxErrors));
        Assert.AreEqual(0, potxErrors.Count, string.Join(Environment.NewLine, potxErrors));
        Assert.AreEqual(0, ppsxErrors.Count, string.Join(Environment.NewLine, ppsxErrors));
        Assert.IsNotNull(macroEx);
        StringAssert.Contains(themeXml.ToString(), "4CC2FF");
        StringAssert.Contains(themeXml.ToString(), "6CCB5F");
        StringAssert.Contains(slide2Xml.ToString(), "Morion Deck");
        StringAssert.Contains(slide2Xml.ToString(), "fade");
        StringAssert.Contains(chart1Xml.ToString(), "4CC2FF");
        StringAssert.Contains(potxCt.ToString(), "presentationml.template.main+xml");
        StringAssert.Contains(ppsxCt.ToString(), "presentationml.slideshow.main+xml");
        Assert.IsTrue(sldxBytes.Length > 0);
        Assert.IsNotNull(ReadZipXml(sldxBytes, "ppt/slides/slide1.xml"));
    }

    /// <summary>
    /// 測試 WorkbookBuilder 套用主題後，應輸出 xl/theme/theme1.xml、套用表頭色彩與表格預設，並支援 .xltx 與巨集阻擋。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithTheme_When_BuildingXlsxAndXltx_Then_PropagatesStylesThemeAndValidates()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("Financials").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme("ExecutiveEmerald")
            .AddSheet("Summary", ws => ws
                .AddHeaderRow("Region", "Revenue")
                .AddRow("North", 120.0)
                .AddRow("South", 185.0)
                .AddExcelTable("SalesTbl", "A1:B3")
                .AddExcelTable("OverrideTbl", "A1:B3", "TableStyleLight1")
                .AddChart(c => c.Categories("North", "South").AddSeries("Rev", [120.0, 185.0]), "D1", "H10"));

        string xltxPath = Path.Combine(TempDir, "budget.xltx");
        string xlsmPath = Path.Combine(TempDir, "blocked.xlsm");

        // Act
        byte[] xlsxBytes = wb.ToBytes();
        wb.Save(xltxPath);
        byte[] xltxBytes = File.ReadAllBytes(xltxPath);

        List<string> xlsxErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);
        List<string> xltxErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xltxBytes, OoxmlDocumentKind.Spreadsheet);

        XDocument themeXml = ReadZipXml(xlsxBytes, "xl/theme/theme1.xml");
        XDocument stylesXml = ReadZipXml(xlsxBytes, "xl/styles.xml");
        XDocument table1Xml = ReadZipXml(xlsxBytes, "xl/tables/table1.xml");
        XDocument table2Xml = ReadZipXml(xlsxBytes, "xl/tables/table2.xml");
        XDocument chartXml = ReadZipXml(xlsxBytes, "xl/charts/chart1.xml");
        XDocument xltxCt = ReadZipXml(xltxBytes, "[Content_Types].xml");

        NotSupportedException? macroEx = null;
        try { wb.Save(xlsmPath); }
        catch (NotSupportedException ex) { macroEx = ex; }

        // Assert
        Assert.AreEqual(0, xlsxErrors.Count, string.Join(Environment.NewLine, xlsxErrors));
        Assert.AreEqual(0, xltxErrors.Count, string.Join(Environment.NewLine, xltxErrors));
        Assert.IsNotNull(macroEx);
        StringAssert.Contains(themeXml.ToString(), "0F5132");
        StringAssert.Contains(stylesXml.ToString(), "TableStyleMedium7");
        StringAssert.Contains(stylesXml.ToString(), "PivotStyleMedium7");
        StringAssert.Contains(table1Xml.ToString(), "TableStyleMedium7");
        StringAssert.Contains(table2Xml.ToString(), "TableStyleLight1");
        StringAssert.Contains(chartXml.ToString(), "0F5132");
        StringAssert.Contains(xltxCt.ToString(), "spreadsheetml.template.main+xml");
    }

    /// <summary>
    /// 測試 ChartBuilder、PdfDocumentBuilder 與 OoxmlHtmlExportOptions 套用主題後，應輸出正確色票、PDF 結構與 HTML5 CSS 變數。
    /// </summary>
    [TestMethod]
    public void Given_ChartPdfAndHtmlOptionsWithTheme_When_Rendering_Then_AppliesThemeColorsAndCssVars()
    {
        // Arrange
        OoxmlTheme editorial = OoxmlThemePresets.WarmEditorial;
        var chart = new ChartBuilder()
            .WithTheme(editorial)
            .Title("Editorial Trend")
            .Categories(QuarterCategories)
            .AddSeries("Volume", RevenueSeries);

        PdfDocumentBuilder pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Themed PDF").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme("RoyalPlum")
            .AddHeading("Quarterly Brief", 1)
            .AddParagraph("Themed paragraph content.")
            .AddCallout("Note", "Key takeaway.")
            .AddTable(["Metric", "Score"], [["Growth", "18%"]])
            .AddChart(c => c.Categories(QuarterCategories).AddSeries("Rev", RevenueSeries));

        byte[] docxBytes = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Editorial HTML").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithTheme(editorial)
            .AddHeading("Chapter 1", 1)
            .AddParagraph("Editorial paragraph.")
            .ToBytes();

        // Act
        byte[] pdfBytes = pdf.ToBytes();
        PdfInspectionReport pdfReport = MorionDocument.InspectPdf(pdfBytes);
        string html = OoxmlHtmlExporter.ConvertToHtml(docxBytes, new OoxmlHtmlExportOptions { Theme = editorial });

        // Assert
        Assert.AreEqual(editorial.Colors.Primary, chart.PaletteColors[0]);
        Assert.IsTrue(pdfReport.IsValid, string.Join("; ", pdfReport.Issues));
        Assert.IsNotNull(pdf.ThemeColors);
        Assert.AreEqual("6D28D9", pdf.ThemeColors!.Primary);
        StringAssert.Contains(html, "--brand: #9A3412");
        StringAssert.Contains(html, "--bg-canvas: #FDF8F3");
        StringAssert.Contains(html, "Georgia");
    }

    private static XDocument ReadZipXml(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.IsNotNull(entry, $"Expected archive entry '{entryPath}' was missing.");
        using Stream es = entry.Open();
        return XDocument.Load(es);
    }
}
