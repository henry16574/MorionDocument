using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PresentationOoxmlExtendedParityTests
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";

    private static readonly string[] QuarterCategories = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly string[] WaterfallCategories = ["Start", "Sales", "COGS", "OpEx", "Total"];
    private static readonly string[] FunnelCategories = ["Leads", "Qualified", "Proposal", "Closed"];
    private static readonly string[] RadarCategories = ["Speed", "Scale", "Quality", "Cost", "UX"];
    private static readonly string[] StockCategories = ["Mon", "Tue", "Wed"];
    private static readonly string[] HierarchyLabels = ["North", "South", "EMEA", "APAC"];

    private static readonly double[] RevenueValues = [120.0, 145.0, 162.0, 198.0];
    private static readonly double[] MarginValues = [18.5, 21.0, 22.4, 25.1];
    private static readonly double[] ScatterXValues = [1.0, 2.5, 4.0, 5.5];
    private static readonly double[] ScatterYValues = [12.0, 28.0, 35.0, 52.0];
    private static readonly double[] BubbleSizeValues = [10.0, 25.0, 40.0, 60.0];
    private static readonly double[] RadarScoreValues = [85.0, 92.0, 88.0, 76.0, 94.0];
    private static readonly double[] StockOpenValues = [100.0, 104.0, 102.0];
    private static readonly double[] StockHighValues = [108.0, 110.0, 112.0];
    private static readonly double[] StockLowValues = [98.0, 101.0, 100.0];
    private static readonly double[] StockCloseValues = [104.0, 102.0, 111.0];
    private static readonly double[] WaterfallValues = [500.0, 240.0, -110.0, -80.0, 550.0];
    private static readonly int[] WaterfallSubtotals = [0, 4];
    private static readonly double[] FunnelValues = [1000.0, 620.0, 290.0, 115.0];
    private static readonly double[] HistogramValues = [12.0, 15.0, 15.5, 18.0, 19.2, 22.0, 25.0, 26.5, 31.0];
    private static readonly double[] BoxWhiskerValues = [10.0, 14.0, 18.0, 21.0, 24.0, 27.0, 35.0];
    private static readonly double[] HierarchyValues = [40.0, 25.0, 20.0, 15.0];

    private static readonly byte[] FakeFontPayload = [0x00, 0x01, 0x00, 0x00, 0x00, 0x0A, 0x00, 0x80, 0x00, 0x03, 0x00, 0x20];
    private static readonly byte[] FakeOlePayload = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0x00, 0x01, 0x02, 0x03];
    private static readonly byte[] MinimalSvgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"120\" height=\"80\"><rect width=\"120\" height=\"80\" fill=\"#0F6CBD\"/></svg>");

    #region Custom SlideMaster, SlideLayout, Placeholders, FormatScheme & 9-Level txStyles

    /// <summary>
    /// 測試自訂 SlideMaster、自訂 SlideLayout、Placeholder 內容綁定、9 階 p:txStyles 與完整 3 層 a:fmtScheme 產生之簡報，能透過 PresentationReader 正確繼承座標與樣式並通過 Office 2021 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_CustomMasterAndLayoutWithPlaceholders_When_BuildingAndReadingDeck_Then_InheritsBoundsAndPassesSdkValidation()
    {
        // Arrange
        int customLayoutIdx = 0;
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithCustomMaster(m => m
                .Name("Corporate Master")
                .BackgroundColor("#F8FAFC")
                .TitleFontSizePt(34.0)
                .BodyFontSizePt(18.0)
                .AddPlaceholder("ftr", 0.7, 6.9, 5.0, 0.4, "10", "Master Footer", 11.0, "#64748B"))
            .AddCustomLayout(l => l
                .Name("Executive Brief")
                .LayoutType("obj")
                .BackgroundColor("#FFFFFF")
                .AddPlaceholder("title", 0.8, 0.5, 11.5, 0.9, name: "Exec Title", defaultFontSizePt: 30.0, defaultTextColorHex: "#0F172A")
                .AddPlaceholder("body", 0.8, 1.7, 11.5, 4.8, placeholderIndex: "1", name: "Exec Body", defaultFontSizePt: 16.0, defaultTextColorHex: "#334155"),
                out customLayoutIdx)
            .AddSlide(s => s
                .WithLayout(customLayoutIdx)
                .AddPlaceholderContent("title", "Q4 Executive Summary")
                .AddPlaceholderContent("body", rt => rt.AddParagraph("Revenue grew 24% YoY across all regions."), "1"))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);
        XDocument masterXml = ReadPackageXml(pptx, "ppt/slideMasters/slideMaster1.xml");
        XDocument themeXml = ReadPackageXml(pptx, "ppt/theme/theme1.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(6, customLayoutIdx);
        Assert.IsTrue(dom.Layouts.Count >= 6);
        Assert.AreEqual("ppt/slideLayouts/slideLayout6.xml", dom.Slides[0].LayoutPartPath);
        PresentationReadShape titleShape = dom.Slides[0].Shapes.First(sh => sh.PlaceholderType == "title");
        PresentationReadShape bodyShape = dom.Slides[0].Shapes.First(sh => sh.PlaceholderType == "body");
        Assert.AreEqual(0.8, titleShape.XInches, 0.01);
        Assert.AreEqual(11.5, titleShape.WInches, 0.01);
        Assert.AreEqual("Q4 Executive Summary", titleShape.Text);
        Assert.AreEqual(1.7, bodyShape.YInches, 0.01);
        Assert.AreEqual(9, masterXml.Descendants(P + "bodyStyle").First().Elements().Count(e => e.Name.LocalName.StartsWith("lvl", StringComparison.Ordinal)));
        XElement fmtScheme = themeXml.Descendants(A + "fmtScheme").First();
        Assert.AreEqual(3, fmtScheme.Element(A + "fillStyleLst")!.Elements().Count());
        Assert.AreEqual(3, fmtScheme.Element(A + "lnStyleLst")!.Elements().Count());
        Assert.AreEqual(3, fmtScheme.Element(A + "effectStyleLst")!.Elements().Count());
        Assert.AreEqual(3, fmtScheme.Element(A + "bgFillStyleLst")!.Elements().Count());
    }

    /// <summary>
    /// 測試當 WithLayout 傳入小於 1 的無效版面索引時，應拋出 ArgumentOutOfRangeException（邊界反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_InvalidLayoutIndexZero_When_WithLayout_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var slide = new PresentationSlideBuilder();

        // Act
        Action act = () => slide.WithLayout(0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region Per-Slide ThemeOverridePart

    /// <summary>
    /// 測試單一投影片掛載 ThemeOverridePart（色彩與字型覆寫）時，PresentationReader 能正確讀取覆寫內容且通過 OpenXmlValidator 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithThemeOverride_When_ReadingPresentation_Then_PreservesOverrideColorsAndFontsWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Override Slide")
                .WithThemeOverride(o => o
                    .Name("DarkAccentOverride")
                    .PrimaryColor("#D97706")
                    .AccentColor("#059669")
                    .HeadingFont("Georgia")
                    .BodyFont("Calibri"))
                .AddTextBox("Highlighted content", 1.0, 2.0, 6.0, 1.0))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        PresentationReadThemeOverride? ovr = dom.Slides[0].ThemeOverride;
        Assert.IsNotNull(ovr);
        Assert.AreEqual("ppt/theme/themeOverride1.xml", ovr.PartPath);
        Assert.AreEqual("D97706", ovr.ColorOverrides["accent1"]);
        Assert.AreEqual("059669", ovr.ColorOverrides["accent2"]);
        Assert.AreEqual("Georgia", ovr.MajorFont);
        Assert.AreEqual("Calibri", ovr.MinorFont);
    }

    /// <summary>
    /// 測試透過 PresentationTemplateEditor.SetThemeOverride 為既有簡報的投影片套用佈景覆寫後，套件維持有效且能讀回新配色。
    /// </summary>
    [TestMethod]
    public void Given_ExistingDeck_When_TemplateEditorSetsThemeOverride_Then_PersistsOverridePartWithZeroSdkErrors()
    {
        // Arrange
        byte[] source = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Base Slide").AddTextBox("Original", 1.0, 2.0, 5.0, 1.0))
            .ToBytes();

        // Act
        byte[] edited = PresentationTemplateEditor.Open(source)
            .SetThemeOverride(1, o => o.PrimaryColor("#7C3AED").HeadingFont("Cambria"))
            .ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(edited);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(dom.Slides[0].ThemeOverride);
        Assert.AreEqual("7C3AED", dom.Slides[0].ThemeOverride!.ColorOverrides["accent1"]);
        Assert.AreEqual("Cambria", dom.Slides[0].ThemeOverride!.MajorFont);
    }

    #endregion

    #region Chart V2, Embedded .xlsx & OoxmlChartReader

    /// <summary>
    /// 測試組合圖表（Combo）含次座標軸、趨勢線、誤差線與內嵌 .xlsx 工作簿（c:externalData）時，PresentationReader 能完整讀回 OoxmlChartReadData 且通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_ComboChartWithEmbeddedWorkbook_When_BuildingAndReadingSlide_Then_EmbedsXlsxAndReadsChartDataWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Financial Combo")
                .AddChart(c => c
                    .Type(ChartType.Combo)
                    .SecondaryType(ChartType.Line)
                    .Title("Revenue vs Margin")
                    .Categories(QuarterCategories)
                    .AddSeries("Revenue", RevenueValues, o => o
                        .Color("#0F6CBD")
                        .WithTrendline(ChartTrendlineType.Linear, displayRSquared: true)
                        .WithErrorBars(ChartErrorBarValueType.Percentage, 5.0))
                    .AddSecondarySeries("Margin %", MarginValues, "#F7630C"),
                    0.8, 1.5, 11.0, 5.0))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);
        bool hasEmbeddedXlsx = PackageContainsPart(pptx, "ppt/embeddings/Microsoft_Excel_Worksheet1.xlsx");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(hasEmbeddedXlsx);
        PresentationReadChart chart = dom.Slides[0].Charts[0];
        Assert.AreEqual("ppt/embeddings/Microsoft_Excel_Worksheet1.xlsx", chart.EmbeddedWorkbookPartPath);
        Assert.IsNotNull(chart.ChartData);
        Assert.AreEqual(ChartType.Combo, chart.ChartData.ChartType);
        Assert.AreEqual("Revenue vs Margin", chart.ChartData.Title);
        Assert.AreEqual(1, chart.ChartData.Series.Count);
        Assert.AreEqual(1, chart.ChartData.SecondarySeries.Count);
        Assert.AreEqual(1, chart.ChartData.Series[0].Trendlines.Count);
        Assert.AreEqual(1, chart.ChartData.Series[0].ErrorBars.Count);
    }

    /// <summary>
    /// 測試散佈圖（Scatter）、氣泡圖（Bubble）、雷達圖（Radar）與股價圖（Stock）四種 Chart V2 圖表皆能通過 OpenXmlValidator 驗證並正確解析。
    /// </summary>
    [TestMethod]
    public void Given_ScatterBubbleRadarAndStockCharts_When_BuildingDeck_Then_AllChartV2TypesPassSdkValidation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddChart(c => c.Type(ChartType.Scatter).Title("Scatter").AddScatterSeries("XY", ScatterXValues, ScatterYValues), 0.5, 0.5, 5.8, 3.0)
                .AddChart(c => c.Type(ChartType.Bubble).Title("Bubble").AddBubbleSeries("Bub", ScatterXValues, ScatterYValues, BubbleSizeValues), 6.8, 0.5, 5.8, 3.0)
                .AddChart(c => c.Type(ChartType.Radar).Title("Radar").Categories(RadarCategories).AddSeries("Score", RadarScoreValues), 0.5, 3.8, 5.8, 3.0)
                .AddChart(c => c.Type(ChartType.Stock).Title("OHLC").Categories(StockCategories).AddStockSeries(StockHighValues, StockLowValues, StockCloseValues, StockOpenValues), 6.8, 3.8, 5.8, 3.0))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(4, dom.Slides[0].Charts.Count);
        Assert.AreEqual(ChartType.Scatter, dom.Slides[0].Charts[0].ChartData!.ChartType);
        Assert.AreEqual(ChartType.Bubble, dom.Slides[0].Charts[1].ChartData!.ChartType);
        Assert.AreEqual(ChartType.Radar, dom.Slides[0].Charts[2].ChartData!.ChartType);
        Assert.AreEqual(ChartType.Stock, dom.Slides[0].Charts[3].ChartData!.ChartType);
    }

    /// <summary>
    /// 測試當 AddChart 明確指定 embedWorkbook 為 false 時，套件不應產生內嵌 .xlsx 檔案且不寫入 c:externalData 參照。
    /// </summary>
    [TestMethod]
    public void Given_ChartWithEmbedWorkbookDisabled_When_BuildingSlide_Then_OmitsEmbeddedWorkbookAndExternalData()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddChart(
                c => c.Type(ChartType.Column).Title("Lightweight").Categories(QuarterCategories).AddSeries("Rev", RevenueValues),
                1.0, 1.5, 10.0, 4.5,
                embedWorkbook: false))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        bool hasEmbeddedXlsx = PackageContainsPart(pptx, "ppt/embeddings/Microsoft_Excel_Worksheet1.xlsx");

        // Assert
        Assert.IsFalse(hasEmbeddedXlsx);
        Assert.IsNull(dom.Slides[0].Charts[0].EmbeddedWorkbookPartPath);
        Assert.IsNull(dom.Slides[0].Charts[0].ChartData!.ExternalDataRelId);
    }

    #endregion

    #region Office 2016+ Extended Charts (cx:*)

    /// <summary>
    /// 測試瀑布圖（Waterfall）延伸圖表含小計索引時，能寫入 cx:chartSpace、經由 PresentationReader 完整讀回並通過 Microsoft 365 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_WaterfallExtendedChart_When_BuildingAndReading_Then_RoundTripsDataAndPassesMicrosoft365Validation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Cash Bridge")
                .AddExtendedChart(ExtendedChartType.Waterfall, m =>
                {
                    m.Title = "Cash Flow Waterfall";
                    m.ShowDataLabels = true;
                    m.Series.Add(new ExtendedChartSeries
                    {
                        Name = "FY26",
                        Categories = WaterfallCategories,
                        Values = WaterfallValues,
                        SubtotalIndices = WaterfallSubtotals
                    });
                }, 0.8, 1.5, 11.5, 5.0))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = ValidateWithOpenXmlSdk(pptx, FileFormatVersions.Microsoft365);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(dom.Slides[0].ExtendedCharts);
        Assert.AreEqual(1, dom.Slides[0].ExtendedCharts!.Count);
        PresentationReadExtendedChart cx = dom.Slides[0].ExtendedCharts![0];
        Assert.AreEqual("ppt/charts/chartEx1.xml", cx.ChartPartPath);
        Assert.IsNotNull(cx.Data);
        Assert.AreEqual(ExtendedChartType.Waterfall, cx.Data.ChartType);
        Assert.AreEqual("Cash Flow Waterfall", cx.Data.Title);
        Assert.AreEqual(5, cx.Data.Series[0].Values.Count);
        CollectionAssert.AreEqual(WaterfallSubtotals, cx.Data.Series[0].SubtotalIndices!.ToArray());
    }

    /// <summary>
    /// 測試階層式 Treemap 與 Sunburst 延伸圖表能正確寫入並讀回，且通過 Microsoft 365 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_TreemapAndSunburstExtendedCharts_When_BuildingAndReading_Then_RoundTripsHierarchicalChartsWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddExtendedChart(ExtendedChartType.Treemap, m =>
                {
                    m.Title = "Regional Share";
                    m.Series.Add(new ExtendedChartSeries { Name = "Share", Categories = HierarchyLabels, Values = HierarchyValues });
                }, 0.6, 1.2, 5.8, 5.2)
                .AddExtendedChart(ExtendedChartType.Sunburst, m =>
                {
                    m.Title = "Segment Rings";
                    m.Series.Add(new ExtendedChartSeries { Name = "Rings", Categories = HierarchyLabels, Values = HierarchyValues });
                }, 6.8, 1.2, 5.8, 5.2))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = ValidateWithOpenXmlSdk(pptx, FileFormatVersions.Microsoft365);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(dom.Slides[0].ExtendedCharts);
        Assert.AreEqual(2, dom.Slides[0].ExtendedCharts!.Count);
        Assert.AreEqual(ExtendedChartType.Treemap, dom.Slides[0].ExtendedCharts![0].Data!.ChartType);
        Assert.AreEqual(ExtendedChartType.Sunburst, dom.Slides[0].ExtendedCharts![1].Data!.ChartType);
    }

    /// <summary>
    /// 測試統計與漏斗型 Histogram、BoxWhisker 與 Funnel 延伸圖表皆能正確讀回並通過 Microsoft 365 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_HistogramBoxWhiskerAndFunnelExtendedCharts_When_BuildingAndReading_Then_RoundTripsAllStatisticalChartsWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddExtendedChart(ExtendedChartType.Histogram, m =>
                {
                    m.Title = "Latency Bins";
                    m.Series.Add(new ExtendedChartSeries { Name = "ms", Values = HistogramValues });
                }, 0.4, 1.0, 4.0, 5.0)
                .AddExtendedChart(ExtendedChartType.BoxWhisker, m =>
                {
                    m.Title = "Quartiles";
                    m.Series.Add(new ExtendedChartSeries { Name = "Dist", Categories = QuarterCategories, Values = BoxWhiskerValues });
                }, 4.6, 1.0, 4.0, 5.0)
                .AddExtendedChart(ExtendedChartType.Funnel, m =>
                {
                    m.Title = "Sales Funnel";
                    m.Series.Add(new ExtendedChartSeries { Name = "Pipeline", Categories = FunnelCategories, Values = FunnelValues });
                }, 8.8, 1.0, 4.0, 5.0))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = ValidateWithOpenXmlSdk(pptx, FileFormatVersions.Microsoft365);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(dom.Slides[0].ExtendedCharts);
        Assert.AreEqual(3, dom.Slides[0].ExtendedCharts!.Count);
        Assert.AreEqual(ExtendedChartType.Histogram, dom.Slides[0].ExtendedCharts![0].Data!.ChartType);
        Assert.AreEqual(ExtendedChartType.BoxWhisker, dom.Slides[0].ExtendedCharts![1].Data!.ChartType);
        Assert.AreEqual(ExtendedChartType.Funnel, dom.Slides[0].ExtendedCharts![2].Data!.ChartType);
    }

    /// <summary>
    /// 測試當 AddExtendedChart 傳入未定義之 ExtendedChartType 列舉值時，應拋出 ArgumentOutOfRangeException（反面分支防禦）。
    /// </summary>
    [TestMethod]
    public void Given_UndefinedExtendedChartType_When_AddExtendedChart_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var slide = new PresentationSlideBuilder();
        var invalidType = (ExtendedChartType)999;

        // Act
        Action act = () => slide.AddExtendedChart(invalidType, _ => { }, 1.0, 1.0, 4.0, 3.0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region SmartArt Diagrams (dgm:* 5 Parts)

    /// <summary>
    /// 測試 BasicProcess SmartArt 圖表能輸出全部 5 個 OOXML 部件、經由 PresentationReader 讀回節點清單並通過 Office 2021 SDK 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_BasicProcessSmartArt_When_BuildingAndReadingSlide_Then_EmitsFivePartsAndReadsNodesWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("Delivery Workflow")
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d =>
                {
                    d.AccentColorHex = "#0F6CBD";
                    d.Nodes.Add(new SmartArtNode("s1", "Discover"));
                    d.Nodes.Add(new SmartArtNode("s2", "Design"));
                    d.Nodes.Add(new SmartArtNode("s3", "Ship"));
                }, 0.8, 1.8, 11.5, 4.2))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/diagrams/data1.xml"));
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/diagrams/layout1.xml"));
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/diagrams/colors1.xml"));
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/diagrams/quickStyle1.xml"));
        Assert.IsTrue(PackageContainsPart(pptx, "ppt/diagrams/drawing1.xml"));
        Assert.IsNotNull(dom.Slides[0].SmartArtDiagrams);
        Assert.AreEqual(1, dom.Slides[0].SmartArtDiagrams!.Count);
        PresentationReadSmartArt sa = dom.Slides[0].SmartArtDiagrams![0];
        Assert.AreEqual(3, sa.Nodes.Count);
        Assert.AreEqual("Discover", sa.Nodes[0].Text);
        Assert.AreEqual("Ship", sa.Nodes[2].Text);
    }

    /// <summary>
    /// 測試其餘 4 種 SmartArt 版面（Hierarchy 含巢狀子節點、BasicCycle、BasicBlockList、BasicRelationship）皆通過 SDK 驗證並保留階層結構。
    /// </summary>
    [TestMethod]
    public void Given_HierarchyCycleBlockListAndRelationshipSmartArts_When_BuildingDeck_Then_AllFiveLayoutsPassSdkValidation()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddSmartArt(SmartArtLayoutKind.Hierarchy, d =>
                {
                    d.Nodes.Add(new SmartArtNode("ceo", "CEO", [new SmartArtNode("vp1", "VP Eng"), new SmartArtNode("vp2", "VP Sales")]));
                }, 0.5, 0.5, 5.8, 3.0)
                .AddSmartArt(SmartArtLayoutKind.BasicCycle, d =>
                {
                    d.Nodes.Add(new SmartArtNode("c1", "Plan"));
                    d.Nodes.Add(new SmartArtNode("c2", "Build"));
                    d.Nodes.Add(new SmartArtNode("c3", "Measure"));
                }, 6.8, 0.5, 5.8, 3.0)
                .AddSmartArt(SmartArtLayoutKind.BasicBlockList, d =>
                {
                    d.Nodes.Add(new SmartArtNode("b1", "Security"));
                    d.Nodes.Add(new SmartArtNode("b2", "Reliability"));
                }, 0.5, 3.8, 5.8, 3.0)
                .AddSmartArt(SmartArtLayoutKind.BasicRelationship, d =>
                {
                    d.Nodes.Add(new SmartArtNode("r1", "Frontend"));
                    d.Nodes.Add(new SmartArtNode("r2", "Backend"));
                }, 6.8, 3.8, 5.8, 3.0))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(dom.Slides[0].SmartArtDiagrams);
        Assert.AreEqual(4, dom.Slides[0].SmartArtDiagrams!.Count);
        SmartArtNode rootNode = dom.Slides[0].SmartArtDiagrams![0].Nodes[0];
        Assert.AreEqual("CEO", rootNode.Text);
        Assert.IsNotNull(rootNode.Children);
        Assert.AreEqual(2, rootNode.Children.Count);
        Assert.AreEqual("VP Eng", rootNode.Children[0].Text);
    }

    /// <summary>
    /// 測試透過 PresentationTemplateEditor.UpdateSmartArtNodeText 修改 SmartArt 節點文字時，會同步更新 data1.xml 與 drawing1.xml 並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithSmartArt_When_TemplateEditorUpdatesNodeText_Then_SynchronizesDataAndDrawingParts()
    {
        // Arrange
        byte[] source = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddSmartArt(SmartArtLayoutKind.BasicProcess, d =>
            {
                d.Nodes.Add(new SmartArtNode("n1", "Draft"));
                d.Nodes.Add(new SmartArtNode("n2", "Review"));
            }, 1.0, 1.5, 10.0, 4.0))
            .ToBytes();

        // Act
        byte[] updated = PresentationTemplateEditor.Open(source)
            .UpdateSmartArtNodeText(slideNumber1Based: 1, nodeIndex: 1, newText: "Approved")
            .ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(updated);
        XDocument drawingDoc = ReadPackageXml(updated, "ppt/diagrams/drawing1.xml");
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("Approved", dom.Slides[0].SmartArtDiagrams![0].Nodes[1].Text);
        Assert.IsTrue(drawingDoc.Descendants().Any(e => e.Name.LocalName == "t" && e.Value == "Approved"));
    }

    /// <summary>
    /// 測試當 UpdateSmartArtNodeText 傳入超出節點總數的索引時，應拋出 ArgumentOutOfRangeException（反面邊界測試）。
    /// </summary>
    [TestMethod]
    public void Given_OutOfRangeSmartArtNodeIndex_When_UpdateSmartArtNodeText_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        byte[] source = MorionDocument.CreatePresentation()
            .AddSlide(s => s.AddSmartArt(SmartArtLayoutKind.BasicProcess, d => d.Nodes.Add(new SmartArtNode("n1", "Only")), 1.0, 1.5, 8.0, 3.0))
            .ToBytes();
        PresentationTemplateEditor editor = PresentationTemplateEditor.Open(source);

        // Act
        Action act = () => editor.UpdateSmartArtNodeText(1, nodeIndex: 5, newText: "Invalid");

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region Advanced Animations (Motion Paths, Interactive Triggers, Repeat/AutoReverse/Rewind)

    /// <summary>
    /// 測試進階動畫（p:animMotion 移動路徑、互動點擊觸發 interactiveSeq、repeatCount、autoRev、rewind 與 delay）能正確寫入讀回並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_MotionPathAndInteractiveTriggerAnimations_When_BuildingAndReadingSlide_Then_RoundTripsTimingAttributesWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddShape(DrawingShapePreset.RoundedRectangle, 1.0, 1.5, 2.5, 1.0, sh => sh.Fill("#0F6CBD").Text("Trigger Button", "#FFFFFF"))
                .AddShape(DrawingShapePreset.Ellipse, 5.0, 2.0, 1.5, 1.5, sh => sh.Fill("#F7630C"))
                .AddMotionPathAnimation("M 0 0 L 0.25 0.15 E", o => o.DurationMs(900).DelayMs(150).RepeatCount(2).AutoReverse(true).Rewind(true))
                .AddAnimationForLastElement(SlideAnimationEffect.Pulse, o => o.TriggerOnShapeClick(2).DurationMs(600).RepeatIndefinitely()))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, dom.Slides[0].Animations.Count);
        PresentationReadAnimation motion = dom.Slides[0].Animations.First(a => a.MotionPath is not null);
        Assert.AreEqual("Motion", motion.Category);
        Assert.AreEqual("M 0 0 L 0.25 0.15 E", motion.MotionPath);
        Assert.AreEqual("2000", motion.RepeatCount);
        Assert.IsTrue(motion.AutoReverse);
        PresentationReadAnimation interactive = dom.Slides[0].Animations.First(a => a.InteractiveTriggerShapeId.HasValue);
        Assert.AreEqual(2u, interactive.InteractiveTriggerShapeId);
        Assert.AreEqual("indefinite", interactive.RepeatCount);
    }

    /// <summary>
    /// 測試投影片僅包含互動點擊觸發動畫而無主序列動畫時，不會輸出空 p:childTnLst 並能通過 Office 2021 SDK 驗證（邊界測試）。
    /// </summary>
    [TestMethod]
    public void Given_SlideWithOnlyInteractiveAnimation_When_BuildingPackage_Then_PassesSdkValidationWithoutEmptyChildList()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddShape(DrawingShapePreset.Rectangle, 1.0, 1.0, 2.0, 1.0, sh => sh.Fill("#0F6CBD"))
                .AddAnimationForLastElement(SlideAnimationEffect.Fade, o => o.TriggerOnShapeClick(2).DurationMs(400)))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(1, dom.Slides[0].Animations.Count);
        Assert.AreEqual(2u, dom.Slides[0].Animations[0].InteractiveTriggerShapeId);
    }

    /// <summary>
    /// 測試空白投影片在未加入任何元件前呼叫 AddMotionPathAnimation 時，應拋出 InvalidOperationException（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_EmptySlide_When_AddMotionPathAnimation_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        var slide = new PresentationSlideBuilder();

        // Act
        Action act = () => slide.AddMotionPathAnimation("M 0 0 L 0.2 0 E");

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    #endregion

    #region WordArt & 3D Shapes

    /// <summary>
    /// 測試 WordArt 文字變形（a:prstTxWarp）於文字方塊、富文字方塊與圖形，及 3D 場景/斜角/立體深度（a:scene3d/a:sp3d）皆能讀回並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_WordArtAndThreeDShapes_When_BuildingAndReadingSlide_Then_PreservesWarpPresetAnd3DWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddTextBox("ARCH TITLE", 0.8, 0.6, 8.0, 1.2, tb => tb.FontSize(36).Bold().WordArtWarp("textArchUp"))
                .AddRichTextBox(0.8, 2.0, 8.0, 1.2, rt => rt.WordArtWarp("textWave1").AddParagraph("Wavy Rich Text"))
                .AddShape(DrawingShapePreset.RoundedRectangle, 1.0, 3.6, 4.5, 2.2, sh => sh
                    .Fill("#0F6CBD")
                    .Text("3D Hero Card", "#FFFFFF", 20, bold: true)
                    .WordArtWarp("textInflate")
                    .ThreeD(d3 => d3
                        .Camera("perspectiveFront")
                        .Lighting("threePt", "tl")
                        .Material("plastic")
                        .TopBevel("circle", 6.0, 6.0)
                        .BottomBevel("angle", 4.0, 4.0)
                        .Extrusion(10.0, "#115EA3")
                        .Contour(1.5, "#FFFFFF"))))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("textArchUp", dom.Slides[0].Shapes[0].WordArtWarpPreset);
        Assert.AreEqual("textWave1", dom.Slides[0].Shapes[1].WordArtWarpPreset);
        PresentationReadShape shape3d = dom.Slides[0].Shapes[2];
        Assert.AreEqual("textInflate", shape3d.WordArtWarpPreset);
        Assert.IsTrue(shape3d.Has3D);
    }

    #endregion

    #region Embedded Fonts & OLE Objects

    /// <summary>
    /// 測試內嵌字型（p:embeddedFontLst 與 FontPart）及內嵌 OLE 物件（p:oleObj 與 EmbeddedObjectPart）能正確打包、讀回並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_EmbeddedFontsAndOleObject_When_BuildingAndReadingDeck_Then_EmitsFontAndOlePartsWithZeroSdkErrors()
    {
        // Arrange
        byte[] previewPng = OoxmlTestFixtures.CreateDeterministicPng(32, 32);
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddEmbeddedFont("Morion Sans", FakeFontPayload, SlideEmbeddedFontStyle.Regular, "fntdata")
            .AddEmbeddedFont("Morion Sans", FakeFontPayload, SlideEmbeddedFontStyle.Bold, "fntdata")
            .AddSlide(s => s
                .Title("Assets Slide")
                .AddOleObject("FinancialModel", "Excel.Sheet.12", FakeOlePayload, 1.0, 1.8, 3.0, 2.0, showAsIcon: true, previewImageBytes: previewPng))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(dom.EmbeddedFonts);
        Assert.AreEqual(1, dom.EmbeddedFonts!.Count);
        Assert.AreEqual("Morion Sans", dom.EmbeddedFonts![0].Typeface);
        Assert.AreEqual("ppt/fonts/font1.fntdata", dom.EmbeddedFonts![0].RegularPartPath);
        Assert.AreEqual("ppt/fonts/font2.fntdata", dom.EmbeddedFonts![0].BoldPartPath);
        Assert.IsNotNull(dom.Slides[0].OleObjects);
        Assert.AreEqual(1, dom.Slides[0].OleObjects!.Count);
        PresentationReadOleObject ole = dom.Slides[0].OleObjects![0];
        Assert.AreEqual("FinancialModel", ole.Name);
        Assert.AreEqual("Excel.Sheet.12", ole.ProgId);
        Assert.IsTrue(ole.ShowAsIcon);
        Assert.AreEqual("ppt/embeddings/oleObject1.bin", ole.ObjectPartPath);
    }

    /// <summary>
    /// 測試當 AddEmbeddedFont 傳入空位元組陣列時，應拋出 ArgumentException（反面參數驗證）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyEmbeddedFontBytes_When_AddEmbeddedFont_Then_ThrowsArgumentException()
    {
        // Arrange
        PresentationBuilder pres = MorionDocument.CreatePresentation();

        // Act
        Action act = () => pres.AddEmbeddedFont("Morion Sans", []);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試當 AddOleObject 傳入空位元組陣列時，應拋出 ArgumentException（反面參數驗證）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyOlePayload_When_AddOleObject_Then_ThrowsArgumentException()
    {
        // Arrange
        var slide = new PresentationSlideBuilder();

        // Act
        Action act = () => slide.AddOleObject("Empty", "Package", [], 1.0, 1.0, 2.0, 2.0);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region Custom & Extended File Properties

    /// <summary>
    /// 測試 docProps/app.xml 延伸屬性與 docProps/custom.xml 全部 5 種 vt 型別（String/Int32/Double/Boolean/DateTime）能完整 round-trip 並通過 SDK 驗證。
    /// </summary>
    [TestMethod]
    public void Given_ExtendedAndAllFiveCustomPropertyTypes_When_BuildingAndReadingDeck_Then_RoundTripsAllPropertiesWithZeroSdkErrors()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .WithMetadata(m => m
                .Title("Board Package")
                .Author("Strategy Office")
                .WithCompany("Morion Corp")
                .WithManager("Alex Lin")
                .WithTemplate("ExecutiveTemplate.potx")
                .WithHyperlinkBase("https://intranet.morion.local/")
                .WithDocSecurity(4)
                .AddCustomProperty("Classification", "Confidential")
                .AddCustomProperty("FiscalYear", 2026)
                .AddCustomProperty("TargetMargin", 24.75)
                .AddCustomProperty("BoardApproved", true)
                .AddCustomProperty("ReviewDate", OoxmlTestFixtures.FixedUtc))
            .AddSlide(s => s.Title("Cover"))
            .ToBytes();

        // Act
        PresentationReadDocument dom = MorionDocument.ReadPresentation(pptx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptx, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(dom.ExtendedProperties);
        Assert.AreEqual("Morion Corp", dom.ExtendedProperties.Company);
        Assert.AreEqual("Alex Lin", dom.ExtendedProperties.Manager);
        Assert.AreEqual("ExecutiveTemplate.potx", dom.ExtendedProperties.Template);
        Assert.AreEqual("https://intranet.morion.local/", dom.ExtendedProperties.HyperlinkBase);
        Assert.AreEqual(4, dom.ExtendedProperties.DocSecurity);
        Assert.IsNotNull(dom.CustomProperties);
        Assert.AreEqual(5, dom.CustomProperties!.Count);
        Assert.AreEqual("Confidential", dom.CustomProperties!.First(p => p.Name == "Classification").StringValue);
        Assert.AreEqual(2026, dom.CustomProperties!.First(p => p.Name == "FiscalYear").Int32Value);
        Assert.AreEqual(24.75, dom.CustomProperties!.First(p => p.Name == "TargetMargin").DoubleValue!.Value, 1e-6);
        Assert.AreEqual(true, dom.CustomProperties!.First(p => p.Name == "BoardApproved").BooleanValue);
        Assert.AreEqual(OoxmlTestFixtures.FixedUtc, dom.CustomProperties!.First(p => p.Name == "ReviewDate").DateTimeValue);
    }

    /// <summary>
    /// 測試 PresentationTemplateEditor.UpdateMetadata 與 SetCustomProperty 能無損修補既有核心中繼資料並新增延伸與自訂屬性。
    /// </summary>
    [TestMethod]
    public void Given_ExistingDeck_When_TemplateEditorUpdatesMetadataAndCustomProperties_Then_PreservesExistingCoreMetadataWithZeroSdkErrors()
    {
        // Arrange
        byte[] source = MorionDocument.CreatePresentation()
            .WithMetadata(m => m.Title("Original Title").Author("Original Author").Subject("Original Subject"))
            .AddSlide(s => s.Title("Slide 1"))
            .ToBytes();

        // Act
        byte[] edited = PresentationTemplateEditor.Open(source)
            .UpdateMetadata(m => m.Title("Updated Title").WithCompany("Morion Labs"))
            .SetCustomProperty(DocumentCustomProperty.FromInt32("RevisionNumber", 7))
            .ToBytes();
        PresentationReadDocument dom = MorionDocument.ReadPresentation(edited);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("Updated Title", dom.Metadata.Title);
        Assert.AreEqual("Original Author", dom.Metadata.Author);
        Assert.AreEqual("Original Subject", dom.Metadata.Subject);
        Assert.AreEqual("Morion Labs", dom.ExtendedProperties!.Company);
        Assert.IsNotNull(dom.CustomProperties);
        Assert.AreEqual(7, dom.CustomProperties!.First(p => p.Name == "RevisionNumber").Int32Value);
    }

    #endregion

    #region Export Fidelity (HTML, PDF & C#)

    /// <summary>
    /// 測試含漸層圖形、旋轉翻轉、虛線框、圖片裁切（a:srcRect）、SmartArt 與延伸圖表的簡報匯出 HTML 時，能正確輸出對應 CSS 與標記。
    /// </summary>
    [TestMethod]
    public void Given_RichExtendedSlide_When_ExportingToHtml_Then_RendersGradientTransformCropSmartArtAndExtendedChart()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(40, 30);
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .AddShape(DrawingShapePreset.RoundedRectangle, 0.5, 0.5, 3.5, 1.5, sh => sh
                    .GradientFill("#0F6CBD", "#107C10", 45.0)
                    .Border("#1E293B", 2.0)
                    .LineStyle(dash: DrawingLineDashStyle.Dash)
                    .Rotation(12.0)
                    .FlipHorizontal(true)
                    .Text("Rotated Card", "#FFFFFF"))
                .AddImage(png, 4.5, 0.5, 2.5, 1.8, o => o.Crop(10.0, 10.0, 10.0, 10.0).AltText("Cropped Visual"))
                .AddConnector(0.5, 2.4, 3.5, 2.4, c => c.Color("#0F6CBD").DashStyle(DrawingLineDashStyle.Dash))
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d =>
                {
                    d.Nodes.Add(new SmartArtNode("a", "Input"));
                    d.Nodes.Add(new SmartArtNode("b", "Output"));
                }, 0.5, 2.8, 5.5, 2.0)
                .AddExtendedChart(ExtendedChartType.Funnel, m =>
                {
                    m.Title = "Conversion";
                    m.Series.Add(new ExtendedChartSeries { Name = "Stages", Categories = FunnelCategories, Values = FunnelValues });
                }, 6.5, 2.8, 5.5, 3.5))
            .ToBytes();

        // Act
        string html = OoxmlHtmlExporter.ConvertToHtml(pptx);

        // Assert
        StringAssert.Contains(html, "linear-gradient(");
        StringAssert.Contains(html, "rotate(12deg)");
        StringAssert.Contains(html, "scaleX(-1)");
        StringAssert.Contains(html, "dashed #1E293B");
        StringAssert.Contains(html, "clip-path:inset(10% 10% 10% 10%)");
        StringAssert.Contains(html, "alt=\"Cropped Visual\"");
        StringAssert.Contains(html, "stroke-dasharray=");
        StringAssert.Contains(html, "slide-smartart");
        StringAssert.Contains(html, "Input");
        StringAssert.Contains(html, "slide-chartex");
        StringAssert.Contains(html, "Conversion");
    }

    /// <summary>
    /// 測試含漸層圖形、SVG 圖片、裁切圖片、SmartArt 與延伸圖表的簡報匯出 PDF 時，能順利產出有效 PDF 位元組串流。
    /// </summary>
    [TestMethod]
    public void Given_RichExtendedSlide_When_ExportingToPdf_Then_ProducesValidPdfWithSmartArtChartExSvgAndGradient()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title("PDF Fidelity")
                .AddShape(DrawingShapePreset.RoundedRectangle, 0.6, 1.4, 3.5, 1.2, sh => sh.GradientFill("#0F6CBD", "#038387", 90.0).Text("Grad Box", "#FFFFFF"))
                .AddImage(MinimalSvgBytes, 4.5, 1.4, 2.2, 1.5)
                .AddImage(png, 7.0, 1.4, 2.2, 1.5, o => o.Crop(10.0, 10.0, 10.0, 10.0))
                .AddSmartArt(SmartArtLayoutKind.BasicProcess, d =>
                {
                    d.Nodes.Add(new SmartArtNode("p1", "Step One"));
                    d.Nodes.Add(new SmartArtNode("p2", "Step Two"));
                }, 0.6, 3.2, 5.8, 2.0)
                .AddExtendedChart(ExtendedChartType.Waterfall, m =>
                {
                    m.Title = "Bridge";
                    m.Series.Add(new ExtendedChartSeries { Name = "Net", Categories = WaterfallCategories, Values = WaterfallValues });
                }, 6.8, 3.2, 5.8, 3.4))
            .ToBytes();

        // Act
        byte[] pdf = OoxmlPdfExporter.ConvertToPdf(pptx);

        // Assert
        Assert.IsTrue(pdf.Length > 1024);
        Assert.AreEqual("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
    }

    /// <summary>
    /// 測試簡報轉 C# 程式碼匯出器（DocumentCSharpExporter）能完整保留隱藏投影片、轉場、群組、連接線、圖表與合併表格儲存格。
    /// </summary>
    [TestMethod]
    public void Given_DeckWithHiddenSlideTransitionGroupConnectorChartAndMergedTable_When_ExportingToCSharp_Then_EmitsFluentBuilderCalls()
    {
        // Arrange
        byte[] pptx = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .WithHidden(true)
                .WithTransition(SlideTransitionKind.Push, SlideTransitionSpeed.Fast, 2500)
                .AddGroup("KPI Group", 0.6, 0.8, 4.2, 1.6, g => g
                    .AddShape(DrawingShapePreset.RoundedRectangle, 0.7, 0.9, 4.0, 1.4, sh => sh.Fill("#0F6CBD").Text("KPI", "#FFFFFF")))
                .AddConnector(4.8, 1.6, 6.0, 1.6, c => c.Preset(SlideConnectorPreset.Bent).Color("#0F6CBD"))
                .AddTable(6.2, 0.8, 5.5, 2.2, tbl => tbl
                    .AddHeaderRow("Region", "Q1", "Q2")
                    .AddRow("Total", "10", "20")
                    .MergeCells(0, 1, 1, 2))
                .AddChart(c => c.Type(ChartType.Line).Title("Growth").Categories(QuarterCategories).AddSeries("ARR", RevenueValues), 0.6, 3.2, 11.0, 3.5))
            .ToBytes();

        // Act
        DocumentCSharpExportResult result = DocumentCSharpExporter.ConvertToCSharp(pptx);

        // Assert
        StringAssert.Contains(result.Code, "slide.WithHidden(true);");
        StringAssert.Contains(result.Code, "slide.WithTransition(SlideTransitionKind.Push, SlideTransitionSpeed.Fast, 2500);");
        StringAssert.Contains(result.Code, "slide.AddGroup(\"KPI Group\"");
        StringAssert.Contains(result.Code, ".AddConnector(");
        StringAssert.Contains(result.Code, ".AddChart(");
        StringAssert.Contains(result.Code, "tbl.MergeCells(0, 1, 1, 2);");
    }

    #endregion

    private static List<string> ValidateWithOpenXmlSdk(byte[] pptxBytes, FileFormatVersions version)
    {
        using var ms = new MemoryStream(pptxBytes, writable: false);
        using PresentationDocument doc = PresentationDocument.Open(ms, isEditable: false);
        var validator = new OpenXmlValidator(version);
        var errors = new List<string>();
        foreach (ValidationErrorInfo err in validator.Validate(doc))
        {
            errors.Add($"{err.Part?.Uri}: {err.ErrorType} - {err.Description} (Path: {err.Path?.XPath})");
        }

        return errors;
    }

    private static bool PackageContainsPart(byte[] pptxBytes, string partPath)
    {
        using var ms = new MemoryStream(pptxBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        return zip.Entries.Any(e => string.Equals(e.FullName.Replace('\\', '/'), partPath, StringComparison.OrdinalIgnoreCase));
    }

    private static XDocument ReadPackageXml(byte[] pptxBytes, string partPath)
    {
        using var ms = new MemoryStream(pptxBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        ZipArchiveEntry entry = zip.Entries.First(e => string.Equals(e.FullName.Replace('\\', '/'), partPath, StringComparison.OrdinalIgnoreCase));
        using Stream stream = entry.Open();
        return XDocument.Load(stream);
    }
}
