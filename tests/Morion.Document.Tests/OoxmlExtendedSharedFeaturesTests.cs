using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Drawing.Diagrams;
using DocumentFormat.OpenXml.Office2016.Drawing.ChartDrawing;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using DspDrawing = DocumentFormat.OpenXml.Office.Drawing.Drawing;

namespace Morion.Document.Tests;

[TestClass]
public sealed class OoxmlExtendedSharedFeaturesTests
{
    private static readonly XNamespace Cx = ExtendedChartXmlWriter.ChartExNamespace;
    private static readonly XNamespace Dgm = "http://schemas.openxmlformats.org/drawingml/2006/diagram";
    private static readonly XNamespace Dsp = "http://schemas.microsoft.com/office/drawing/2008/diagram";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    private static readonly string[] WaterfallCategories = ["Start", "Product Sales", "Services", "Operating Cost", "Net Total"];
    private static readonly double[] WaterfallValues = [100.0, 45.5, 22.0, -31.5, 136.0];
    private static readonly int[] WaterfallSubtotals = [4];

    private static readonly string[] TreemapCategories = ["Cloud", "Analytics", "Security", "IoT"];
    private static readonly double[] TreemapValues = [420.0, 260.0, 185.0, 95.0];

    private static readonly string[] SunburstCategories = ["APAC", "EMEA", "Americas"];
    private static readonly double[] SunburstValues = [310.0, 290.0, 400.0];

    private static readonly double[] HistogramSamples = [12.0, 14.5, 15.0, 18.2, 21.0, 22.5, 24.0, 29.5];

    private static readonly string[] BoxCategories = ["Team A", "Team A", "Team A", "Team B", "Team B", "Team B"];
    private static readonly double[] BoxValuesSeries1 = [42.0, 55.0, 61.0, 48.0, 52.0, 74.0];
    private static readonly double[] BoxValuesSeries2 = [38.0, 49.0, 58.0, 44.0, 57.0, 69.0];

    private static readonly string[] FunnelStages = ["Visitors", "Signups", "Trials", "Paid"];
    private static readonly double[] FunnelCounts = [10000.0, 2400.0, 720.0, 185.0];
    private static readonly double[] NonFiniteValues = [1.0, double.NaN];
    private static readonly int[] NegativeSubtotals = [-1];

    private static readonly string[] ExpectedHierarchyLines =
    [
        "CEO",
        "VP Engineering",
        "Platform Team",
        "Core Runtime",
        "VP Product"
    ];

    #region Extended Charts (cx:*)

    /// <summary>測試 Waterfall 延伸圖表含小計索引與資料標籤序列化、往返讀取及 Microsoft 365 結構驗證皆零錯誤。</summary>
    [TestMethod]
    public void Given_WaterfallChartWithSubtotals_When_BuildingAndReading_Then_RoundTripsAndPassesMicrosoft365Validation()
    {
        // Arrange
        var model = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Waterfall,
            Title = "FY26 Cash Flow Bridge",
            ShowLegend = true,
            ShowDataLabels = true
        };
        model.Series.Add(new ExtendedChartSeries
        {
            Name = "Bridge",
            Categories = WaterfallCategories,
            Values = WaterfallValues,
            SubtotalIndices = WaterfallSubtotals
        });

        // Act
        string xml = ExtendedChartXmlWriter.BuildChartExXml(model);
        XDocument doc = XDocument.Parse(xml);
        List<string> errors = ValidateChartExMicrosoft365(doc);
        ExtendedChartReadData read = ExtendedChartXmlReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ExtendedChartType.Waterfall, read.ChartType);
        Assert.AreEqual("FY26 Cash Flow Bridge", read.Title);
        Assert.IsTrue(read.HasLegend);
        Assert.AreEqual(1, read.Series.Count);
        Assert.AreEqual("Bridge", read.Series[0].Name);
        CollectionAssert.AreEqual(WaterfallCategories, read.Series[0].Categories.ToList());
        CollectionAssert.AreEqual(WaterfallValues, read.Series[0].Values.ToList());
        IReadOnlyList<int>? subtotals = read.Series[0].SubtotalIndices;
        Assert.IsNotNull(subtotals);
        CollectionAssert.AreEqual(WaterfallSubtotals, subtotals.ToList());
    }

    /// <summary>測試 Treemap 延伸圖表不產出直角座標軸、包含 parentLabelLayout 且通過 Microsoft 365 驗證與往返讀取。</summary>
    [TestMethod]
    public void Given_TreemapChart_When_BuildingAndReading_Then_RoundTripsWithoutAxesAndPassesMicrosoft365Validation()
    {
        // Arrange
        var model = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Treemap,
            Title = "Revenue Breakdown",
            ShowLegend = true,
            ShowDataLabels = true
        };
        model.Series.Add(new ExtendedChartSeries
        {
            Name = "Segments",
            Categories = TreemapCategories,
            Values = TreemapValues
        });

        // Act
        string xml = ExtendedChartXmlWriter.BuildChartExXml(model);
        XDocument doc = XDocument.Parse(xml);
        List<string> errors = ValidateChartExMicrosoft365(doc);
        ExtendedChartReadData read = ExtendedChartXmlReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(0, doc.Descendants(Cx + "axis").Count());
        Assert.AreEqual("banner", (string?)doc.Descendants(Cx + "parentLabelLayout").First().Attribute("val"));
        Assert.AreEqual(ExtendedChartType.Treemap, read.ChartType);
        Assert.AreEqual("Revenue Breakdown", read.Title);
        CollectionAssert.AreEqual(TreemapCategories, read.Series[0].Categories.ToList());
        CollectionAssert.AreEqual(TreemapValues, read.Series[0].Values.ToList());
    }

    /// <summary>測試 Sunburst 延伸圖表省略圖例與座標軸，通過 Microsoft 365 結構驗證並正確還原資料。</summary>
    [TestMethod]
    public void Given_SunburstChart_When_BuildingAndReading_Then_RoundTripsWithoutAxesAndPassesMicrosoft365Validation()
    {
        // Arrange
        var model = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Sunburst,
            Title = "Regional Share",
            ShowLegend = false,
            ShowDataLabels = false
        };
        model.Series.Add(new ExtendedChartSeries
        {
            Name = "Regions",
            Categories = SunburstCategories,
            Values = SunburstValues
        });

        // Act
        string xml = ExtendedChartXmlWriter.BuildChartExXml(model);
        XDocument doc = XDocument.Parse(xml);
        List<string> errors = ValidateChartExMicrosoft365(doc);
        ExtendedChartReadData read = ExtendedChartXmlReader.Read(Encoding.UTF8.GetBytes(xml));

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(0, doc.Descendants(Cx + "axis").Count());
        Assert.AreEqual(ExtendedChartType.Sunburst, read.ChartType);
        Assert.AreEqual("Regional Share", read.Title);
        Assert.IsFalse(read.HasLegend);
        CollectionAssert.AreEqual(SunburstCategories, read.Series[0].Categories.ToList());
        CollectionAssert.AreEqual(SunburstValues, read.Series[0].Values.ToList());
    }

    /// <summary>測試 Histogram 延伸圖表以純數值樣本產出 clusteredColumn + binning 並通過 Microsoft 365 驗證與往返讀取。</summary>
    [TestMethod]
    public void Given_HistogramChartWithoutCategories_When_BuildingAndReading_Then_RoundTripsWithBinningAndPassesMicrosoft365Validation()
    {
        // Arrange
        var model = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Histogram,
            Title = "Latency Distribution",
            ShowLegend = false
        };
        model.Series.Add(new ExtendedChartSeries
        {
            Name = "Samples",
            Values = HistogramSamples
        });

        // Act
        string xml = ExtendedChartXmlWriter.BuildChartExXml(model);
        XDocument doc = XDocument.Parse(xml);
        List<string> errors = ValidateChartExMicrosoft365(doc);
        ExtendedChartReadData read = ExtendedChartXmlReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual("clusteredColumn", (string?)doc.Descendants(Cx + "series").First().Attribute("layoutId"));
        Assert.AreEqual(1, doc.Descendants(Cx + "binning").Count());
        Assert.AreEqual(ExtendedChartType.Histogram, read.ChartType);
        Assert.AreEqual(0, read.Series[0].Categories.Count);
        CollectionAssert.AreEqual(HistogramSamples, read.Series[0].Values.ToList());
    }

    /// <summary>測試 BoxWhisker 延伸圖表支援多數列與統計四分位設定，通過 Microsoft 365 驗證並完整往返。</summary>
    [TestMethod]
    public void Given_BoxWhiskerChart_When_BuildingAndReading_Then_RoundTripsWithStatisticsAndPassesMicrosoft365Validation()
    {
        // Arrange
        var model = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.BoxWhisker,
            Title = "Sprint Velocity",
            ShowLegend = true
        };
        model.Series.Add(new ExtendedChartSeries
        {
            Name = "H1",
            Categories = BoxCategories,
            Values = BoxValuesSeries1
        });
        model.Series.Add(new ExtendedChartSeries
        {
            Name = "H2",
            Categories = BoxCategories,
            Values = BoxValuesSeries2
        });

        // Act
        string xml = ExtendedChartXmlWriter.BuildChartExXml(model);
        XDocument doc = XDocument.Parse(xml);
        List<string> errors = ValidateChartExMicrosoft365(doc);
        ExtendedChartReadData read = ExtendedChartXmlReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual("exclusive", (string?)doc.Descendants(Cx + "statistics").First().Attribute("quartileMethod"));
        Assert.AreEqual(ExtendedChartType.BoxWhisker, read.ChartType);
        Assert.AreEqual(2, read.Series.Count);
        Assert.AreEqual("H1", read.Series[0].Name);
        Assert.AreEqual("H2", read.Series[1].Name);
        CollectionAssert.AreEqual(BoxValuesSeries1, read.Series[0].Values.ToList());
        CollectionAssert.AreEqual(BoxValuesSeries2, read.Series[1].Values.ToList());
    }

    /// <summary>測試 Funnel 延伸圖表序列化、往返讀取及 Microsoft 365 結構驗證皆零錯誤。</summary>
    [TestMethod]
    public void Given_FunnelChart_When_BuildingAndReading_Then_RoundTripsAndPassesMicrosoft365Validation()
    {
        // Arrange
        var model = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Funnel,
            Title = "Conversion Pipeline",
            ShowLegend = false,
            ShowDataLabels = true
        };
        model.Series.Add(new ExtendedChartSeries
        {
            Name = "Pipeline",
            Categories = FunnelStages,
            Values = FunnelCounts
        });

        // Act
        string xml = ExtendedChartXmlWriter.BuildChartExXml(model);
        XDocument doc = XDocument.Parse(xml);
        List<string> errors = ValidateChartExMicrosoft365(doc);
        ExtendedChartReadData read = ExtendedChartXmlReader.Read(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(ExtendedChartType.Funnel, read.ChartType);
        Assert.AreEqual("Conversion Pipeline", read.Title);
        Assert.IsFalse(read.HasLegend);
        CollectionAssert.AreEqual(FunnelStages, read.Series[0].Categories.ToList());
        CollectionAssert.AreEqual(FunnelCounts, read.Series[0].Values.ToList());
    }

    /// <summary>測試 ExtendedChartXmlReader 可從 UTF-8 位元組解析外部工具產生的 cx:rich 富文字標題。</summary>
    [TestMethod]
    public void Given_ChartExWithRichTitleText_When_ReadingUtf8Bytes_Then_ExtractsRichParagraphTitle()
    {
        // Arrange
        const string rawXml =
            """
            <?xml version="1.0" encoding="utf-8" standalone="yes"?>
            <cx:chartSpace xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:cx="http://schemas.microsoft.com/office/drawing/2014/chartex">
              <cx:chartData>
                <cx:data id="0">
                  <cx:strDim type="cat"><cx:lvl ptCount="1"><cx:pt idx="0">Only</cx:pt></cx:lvl></cx:strDim>
                  <cx:numDim type="val"><cx:lvl ptCount="1"><cx:pt idx="0">77.5</cx:pt></cx:lvl></cx:numDim>
                </cx:data>
              </cx:chartData>
              <cx:chart>
                <cx:title><cx:tx><cx:rich><a:bodyPr /><a:lstStyle /><a:p><a:r><a:t>Rich Title</a:t></a:r></a:p></cx:rich></cx:tx></cx:title>
                <cx:plotArea><cx:plotAreaRegion><cx:series layoutId="funnel"><cx:dataId val="0" /></cx:series></cx:plotAreaRegion></cx:plotArea>
              </cx:chart>
            </cx:chartSpace>
            """;
        byte[] utf8 = Encoding.UTF8.GetBytes(rawXml);

        // Act
        ExtendedChartReadData read = ExtendedChartXmlReader.Read(utf8);

        // Assert
        Assert.AreEqual(ExtendedChartType.Funnel, read.ChartType);
        Assert.AreEqual("Rich Title", read.Title);
        Assert.AreEqual(1, read.Series.Count);
        Assert.AreEqual(77.5, read.Series[0].Values[0], 1e-9);
    }

    /// <summary>測試傳入 null 的 ExtendedChartModel 時，BuildChartExXml 應拋出 ArgumentNullException。</summary>
    [TestMethod]
    public void Given_NullExtendedChartModel_When_BuildingChartExXml_Then_ThrowsArgumentNullException()
    {
        // Arrange
        ExtendedChartModel model = null!;

        // Act
        Action act = () => _ = ExtendedChartXmlWriter.BuildChartExXml(model);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    /// <summary>測試傳入未定義的 ExtendedChartType 列舉值時，BuildChartExXml 應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_UndefinedExtendedChartType_When_BuildingChartExXml_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var model = new ExtendedChartModel { ChartType = (ExtendedChartType)999 };
        model.Series.Add(new ExtendedChartSeries { Values = HistogramSamples });

        // Act
        Action act = () => _ = ExtendedChartXmlWriter.BuildChartExXml(model);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試傳入空數列集合的 ExtendedChartModel 時，BuildChartExXml 應拋出 ArgumentException。</summary>
    [TestMethod]
    public void Given_EmptySeriesList_When_BuildingChartExXml_Then_ThrowsArgumentException()
    {
        // Arrange
        var model = new ExtendedChartModel { ChartType = ExtendedChartType.Waterfall };

        // Act
        Action act = () => _ = ExtendedChartXmlWriter.BuildChartExXml(model);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試數列包含非有限數值（NaN）時，BuildChartExXml 應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_NonFiniteSeriesValue_When_BuildingChartExXml_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var model = new ExtendedChartModel { ChartType = ExtendedChartType.Histogram };
        model.Series.Add(new ExtendedChartSeries { Values = NonFiniteValues });

        // Act
        Action act = () => _ = ExtendedChartXmlWriter.BuildChartExXml(model);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試 Waterfall 小計索引為負數時，BuildChartExXml 應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_NegativeSubtotalIndex_When_BuildingChartExXml_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var model = new ExtendedChartModel { ChartType = ExtendedChartType.Waterfall };
        model.Series.Add(new ExtendedChartSeries
        {
            Categories = WaterfallCategories,
            Values = WaterfallValues,
            SubtotalIndices = NegativeSubtotals
        });

        // Act
        Action act = () => _ = ExtendedChartXmlWriter.BuildChartExXml(model);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試傳入空 UTF-8 位元組陣列給 ExtendedChartXmlReader 時，應拋出 InvalidDataException。</summary>
    [TestMethod]
    public void Given_EmptyUtf8Payload_When_ReadingChartEx_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] empty = [];

        // Act
        Action act = () => _ = ExtendedChartXmlReader.Read(empty);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試 ChartEx XML 包含未知的 layoutId 時，ExtendedChartXmlReader 應拋出 InvalidDataException。</summary>
    [TestMethod]
    public void Given_UnknownLayoutIdInChartExXml_When_Reading_Then_ThrowsInvalidDataException()
    {
        // Arrange
        XDocument invalidDoc = XDocument.Parse(
            """
            <cx:chartSpace xmlns:cx="http://schemas.microsoft.com/office/drawing/2014/chartex">
              <cx:chartData><cx:data id="0"><cx:numDim type="val"><cx:lvl ptCount="0" /></cx:numDim></cx:data></cx:chartData>
              <cx:chart><cx:plotArea><cx:plotAreaRegion><cx:series layoutId="unknownChart"><cx:dataId val="0" /></cx:series></cx:plotAreaRegion></cx:plotArea></cx:chart>
            </cx:chartSpace>
            """);

        // Act
        Action act = () => _ = ExtendedChartXmlReader.Read(invalidDoc);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    #endregion

    #region Cross-Format SmartArt (dgm:* & dsp:drawing)

    /// <summary>測試 BasicProcess SmartArt 產生之五個 XML 部件皆通過 Office 2021 驗證，且非 GUID 邏輯識別碼可無損往返。</summary>
    [TestMethod]
    public void Given_BasicProcessModel_When_BuildingParts_Then_AllFivePartsPassOffice2021ValidationAndRoundTripNodes()
    {
        // Arrange
        var model = new SmartArtDiagramModel
        {
            Layout = SmartArtLayoutKind.BasicProcess,
            AccentColorHex = "0F6CBD"
        };
        model.Nodes.Add(new SmartArtNode("step-1", "Discover"));
        model.Nodes.Add(new SmartArtNode("step-2", "Design"));
        model.Nodes.Add(new SmartArtNode("step-3", "Deliver"));

        // Act
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        List<string> errors = ValidateAllFiveSmartArtPartsOffice2021(parts);
        IReadOnlyList<SmartArtNode> nodes = SmartArtXmlCodec.ReadNodes(XDocument.Parse(parts.DataXml));
        XDocument drawingDoc = XDocument.Parse(parts.DrawingXml);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(3, nodes.Count);
        Assert.AreEqual("step-1", nodes[0].Id);
        Assert.AreEqual("Discover", nodes[0].Text);
        Assert.AreEqual("step-2", nodes[1].Id);
        Assert.AreEqual("Design", nodes[1].Text);
        Assert.AreEqual("step-3", nodes[2].Id);
        Assert.AreEqual("Deliver", nodes[2].Text);
        Assert.AreEqual(2, drawingDoc.Descendants(A + "prstGeom").Count(g => string.Equals((string?)g.Attribute("prst"), "rightArrow", StringComparison.Ordinal)));
    }

    /// <summary>測試 BasicCycle SmartArt 套用自訂 # 前綴強調色與橢圓版面，五個 XML 部件皆通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_BasicCycleModel_When_BuildingParts_Then_AllFivePartsPassOffice2021ValidationAndUseEllipses()
    {
        // Arrange
        var model = new SmartArtDiagramModel
        {
            Layout = SmartArtLayoutKind.BasicCycle,
            AccentColorHex = "#107C10"
        };
        model.Nodes.Add(new SmartArtNode("1", "Plan"));
        model.Nodes.Add(new SmartArtNode("2", "Do"));
        model.Nodes.Add(new SmartArtNode("3", "Check"));
        model.Nodes.Add(new SmartArtNode("4", "Act"));

        // Act
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        List<string> errors = ValidateAllFiveSmartArtPartsOffice2021(parts);
        XDocument colorsDoc = XDocument.Parse(parts.ColorsXml);
        XDocument drawingDoc = XDocument.Parse(parts.DrawingXml);
        IReadOnlyList<SmartArtNode> nodes = SmartArtXmlCodec.ReadNodes(XDocument.Parse(parts.DataXml));

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(4, nodes.Count);
        Assert.AreEqual("107C10", (string?)colorsDoc.Descendants(A + "srgbClr").First().Attribute("val"));
        Assert.AreEqual(4, drawingDoc.Descendants(A + "prstGeom").Count(g => string.Equals((string?)g.Attribute("prst"), "ellipse", StringComparison.Ordinal)));
    }

    /// <summary>測試 Hierarchy SmartArt 支援多層巢狀子節點建構、五部件 Office 2021 驗證通過且完整還原樹狀結構。</summary>
    [TestMethod]
    public void Given_HierarchyModelWithNestedChildren_When_BuildingAndReading_Then_PreservesTreeAndPassesOffice2021Validation()
    {
        // Arrange
        var model = new SmartArtDiagramModel
        {
            Layout = SmartArtLayoutKind.Hierarchy,
            AccentColorHex = "2B579A"
        };
        model.Nodes.Add(new SmartArtNode(
            "ceo",
            "CEO",
            [
                new SmartArtNode(
                    "vp-eng",
                    "VP Engineering",
                    [
                        new SmartArtNode("plat", "Platform Team"),
                        new SmartArtNode("core", "Core Runtime")
                    ]),
                new SmartArtNode("vp-prod", "VP Product")
            ]));

        // Act
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        List<string> errors = ValidateAllFiveSmartArtPartsOffice2021(parts);
        IReadOnlyList<SmartArtNode> roots = SmartArtXmlCodec.ReadNodes(XDocument.Parse(parts.DataXml));

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(1, roots.Count);
        Assert.AreEqual("ceo", roots[0].Id);
        IReadOnlyList<SmartArtNode>? ceoChildren = roots[0].Children;
        Assert.IsNotNull(ceoChildren);
        Assert.AreEqual(2, ceoChildren.Count);
        Assert.AreEqual("vp-eng", ceoChildren[0].Id);
        IReadOnlyList<SmartArtNode>? engChildren = ceoChildren[0].Children;
        Assert.IsNotNull(engChildren);
        Assert.AreEqual(2, engChildren.Count);
        Assert.AreEqual("Core Runtime", engChildren[1].Text);
        Assert.AreEqual("VP Product", ceoChildren[1].Text);
        Assert.IsNull(ceoChildren[1].Children);
    }

    /// <summary>測試 BasicBlockList SmartArt 使用淺色強調色自動選用深色文字對比，且五部件皆通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_BasicBlockListModel_When_BuildingParts_Then_AllFivePartsPassOffice2021ValidationAndUsesDarkTextOnLightFill()
    {
        // Arrange
        var model = new SmartArtDiagramModel
        {
            Layout = SmartArtLayoutKind.BasicBlockList,
            AccentColorHex = "E8F4FD"
        };
        model.Nodes.Add(new SmartArtNode("b1", "Reliability"));
        model.Nodes.Add(new SmartArtNode("b2", "Security"));
        model.Nodes.Add(new SmartArtNode("b3", "Performance"));
        model.Nodes.Add(new SmartArtNode("b4", "Observability"));

        // Act
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        List<string> errors = ValidateAllFiveSmartArtPartsOffice2021(parts);
        XDocument colorsDoc = XDocument.Parse(parts.ColorsXml);
        IReadOnlyList<SmartArtNode> nodes = SmartArtXmlCodec.ReadNodes(XDocument.Parse(parts.DataXml));

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(4, nodes.Count);
        string? txFill = (string?)colorsDoc.Descendants(Dgm + "txFillClrLst").First().Element(A + "srgbClr")?.Attribute("val");
        Assert.AreEqual("1F1F1F", txFill);
    }

    /// <summary>測試 BasicRelationship SmartArt 產出雙向箭頭連接並通過 Office 2021 五部件驗證。</summary>
    [TestMethod]
    public void Given_BasicRelationshipModel_When_BuildingParts_Then_AllFivePartsPassOffice2021ValidationAndIncludeConnectors()
    {
        // Arrange
        var model = new SmartArtDiagramModel
        {
            Layout = SmartArtLayoutKind.BasicRelationship,
            AccentColorHex = "744DA9"
        };
        model.Nodes.Add(new SmartArtNode("rel-a", "Supply"));
        model.Nodes.Add(new SmartArtNode("rel-b", "Demand"));

        // Act
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        List<string> errors = ValidateAllFiveSmartArtPartsOffice2021(parts);
        XDocument drawingDoc = XDocument.Parse(parts.DrawingXml);
        IReadOnlyList<SmartArtNode> nodes = SmartArtXmlCodec.ReadNodes(XDocument.Parse(parts.DataXml));

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(2, nodes.Count);
        Assert.AreEqual(1, drawingDoc.Descendants(A + "prstGeom").Count(g => string.Equals((string?)g.Attribute("prst"), "leftRightArrow", StringComparison.Ordinal)));
    }

    /// <summary>測試空節點集合的 SmartArtDiagramModel 仍產出合法五部件 XML，且讀取回傳空集合。</summary>
    [TestMethod]
    public void Given_EmptyNodesModel_When_BuildingParts_Then_AllFivePartsPassOffice2021ValidationAndReadReturnsEmpty()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess };

        // Act
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        List<string> errors = ValidateAllFiveSmartArtPartsOffice2021(parts);
        IReadOnlyList<SmartArtNode> nodes = SmartArtXmlCodec.ReadNodes(XDocument.Parse(parts.DataXml));

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(0, nodes.Count);
    }

    /// <summary>測試 UpdateNodeText 同時更新 dataModel 與 dsp:drawing 中對應節點文字，且更新後仍通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_ValidDataAndDrawingDocs_When_UpdatingNodeText_Then_UpdatesBothPartsAndPreservesSchemaValidity()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess };
        model.Nodes.Add(new SmartArtNode("n1", "Initial"));
        model.Nodes.Add(new SmartArtNode("n2", "Draft"));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        XDocument dataDoc = XDocument.Parse(parts.DataXml);
        XDocument drawingDoc = XDocument.Parse(parts.DrawingXml);

        // Act
        bool updated = SmartArtXmlCodec.UpdateNodeText(dataDoc, drawingDoc, 1, "Approved Final");
        IReadOnlyList<SmartArtNode> nodesAfter = SmartArtXmlCodec.ReadNodes(dataDoc);
        string? secondShapeText = drawingDoc.Descendants(Dsp + "sp")
            .ElementAt(2) // index 0 = Node 1, index 1 = Arrow 1, index 2 = Node 2
            .Descendants(A + "t")
            .FirstOrDefault()?.Value;
        List<string> dataErrors = ValidateElementOffice2021(new DataModelRoot(dataDoc.Root!.ToString(SaveOptions.DisableFormatting)));
        List<string> drawingErrors = ValidateElementOffice2021(new DspDrawing(drawingDoc.Root!.ToString(SaveOptions.DisableFormatting)));

        // Assert
        Assert.IsTrue(updated);
        Assert.AreEqual("Initial", nodesAfter[0].Text);
        Assert.AreEqual("Approved Final", nodesAfter[1].Text);
        Assert.AreEqual("Approved Final", secondShapeText);
        Assert.AreEqual(0, dataErrors.Count, string.Join(Environment.NewLine, dataErrors));
        Assert.AreEqual(0, drawingErrors.Count, string.Join(Environment.NewLine, drawingErrors));
    }

    /// <summary>測試三參數重載 UpdateNodeText(dataDoc, nodeIndex, newText) 僅更新資料模型並回傳 true。</summary>
    [TestMethod]
    public void Given_ValidDataDocOnly_When_UpdatingNodeTextOverload_Then_UpdatesDataModelAndReturnsTrue()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicBlockList };
        model.Nodes.Add(new SmartArtNode("k1", "Alpha"));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        XDocument dataDoc = XDocument.Parse(parts.DataXml);

        // Act
        bool updated = SmartArtXmlCodec.UpdateNodeText(dataDoc, 0, "Omega");
        IReadOnlyList<SmartArtNode> nodesAfter = SmartArtXmlCodec.ReadNodes(dataDoc);

        // Assert
        Assert.IsTrue(updated);
        Assert.AreEqual("Omega", nodesAfter[0].Text);
    }

    /// <summary>測試傳入越界或負數節點索引呼叫 UpdateNodeText 時應回傳 false 且不更動既有內容。</summary>
    [TestMethod]
    public void Given_OutOfRangeNodeIndex_When_UpdatingNodeText_Then_ReturnsFalseWithoutModifyingXml()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess };
        model.Nodes.Add(new SmartArtNode("s1", "Unchanged"));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        XDocument dataDoc = XDocument.Parse(parts.DataXml);

        // Act
        bool updated = SmartArtXmlCodec.UpdateNodeText(dataDoc, 5, "ShouldNotApply");
        IReadOnlyList<SmartArtNode> nodesAfter = SmartArtXmlCodec.ReadNodes(dataDoc);

        // Assert
        Assert.IsFalse(updated);
        Assert.AreEqual("Unchanged", nodesAfter[0].Text);
    }

    /// <summary>測試 ExtractPlainTextLines 以前序走訪擷取階層式 SmartArt 所有非空文字行。</summary>
    [TestMethod]
    public void Given_HierarchicalDataModel_When_ExtractingPlainTextLines_Then_ReturnsPreOrderNonEmptyLines()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.Hierarchy };
        model.Nodes.Add(new SmartArtNode(
            "ceo",
            "CEO",
            [
                new SmartArtNode(
                    "vp-eng",
                    "VP Engineering",
                    [
                        new SmartArtNode("plat", "Platform Team\nCore Runtime")
                    ]),
                new SmartArtNode("vp-prod", "VP Product")
            ]));
        SmartArtPackageParts parts = SmartArtXmlCodec.BuildParts(model);
        XDocument dataDoc = XDocument.Parse(parts.DataXml);

        // Act
        IReadOnlyList<string> lines = SmartArtXmlCodec.ExtractPlainTextLines(dataDoc);

        // Assert
        CollectionAssert.AreEqual(ExpectedHierarchyLines, lines.ToList());
    }

    /// <summary>測試 ExtendedChartXmlWriter 與 SmartArtXmlCodec 公開的 OPC 命名空間、內容型別與關聯常數完全符合標準規範。</summary>
    [TestMethod]
    public void Given_SharedOoxmlConstants_When_Inspecting_Then_MatchStandardOpcAndOpenXmlUris()
    {
        // Arrange
        const string expectedChartExNs = "http://schemas.microsoft.com/office/drawing/2014/chartex";

        // Act
        string actualChartExNs = ExtendedChartXmlWriter.ChartExNamespace;

        // Assert
        Assert.AreEqual(expectedChartExNs, actualChartExNs);
        Assert.AreEqual("application/vnd.ms-office.chartex+xml", ExtendedChartXmlWriter.ChartExContentType);
        Assert.AreEqual("http://schemas.microsoft.com/office/2014/relationships/chartEx", ExtendedChartXmlWriter.ChartExRelType);
        Assert.AreEqual("application/vnd.openxmlformats-officedocument.drawingml.diagramData+xml", SmartArtXmlCodec.DataContentType);
        Assert.AreEqual("application/vnd.openxmlformats-officedocument.drawingml.diagramLayout+xml", SmartArtXmlCodec.LayoutContentType);
        Assert.AreEqual("application/vnd.openxmlformats-officedocument.drawingml.diagramColors+xml", SmartArtXmlCodec.ColorsContentType);
        Assert.AreEqual("application/vnd.openxmlformats-officedocument.drawingml.diagramStyle+xml", SmartArtXmlCodec.QuickStyleContentType);
        Assert.AreEqual("application/vnd.ms-office.drawingml.diagramDrawing+xml", SmartArtXmlCodec.DrawingContentType);
        Assert.AreEqual("http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramData", SmartArtXmlCodec.DataRelType);
        Assert.AreEqual("http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramLayout", SmartArtXmlCodec.LayoutRelType);
        Assert.AreEqual("http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramColors", SmartArtXmlCodec.ColorsRelType);
        Assert.AreEqual("http://schemas.openxmlformats.org/officeDocument/2006/relationships/diagramQuickStyle", SmartArtXmlCodec.QuickStyleRelType);
        Assert.AreEqual("http://schemas.microsoft.com/office/2007/relationships/diagramDrawing", SmartArtXmlCodec.DrawingRelType);
    }

    /// <summary>測試傳入 null 的 SmartArtDiagramModel 時，BuildParts 應拋出 ArgumentNullException。</summary>
    [TestMethod]
    public void Given_NullSmartArtModel_When_BuildingParts_Then_ThrowsArgumentNullException()
    {
        // Arrange
        SmartArtDiagramModel model = null!;

        // Act
        Action act = () => _ = SmartArtXmlCodec.BuildParts(model);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    /// <summary>測試傳入未定義的 SmartArtLayoutKind 列舉值時，BuildParts 應拋出 ArgumentOutOfRangeException。</summary>
    [TestMethod]
    public void Given_UndefinedSmartArtLayout_When_BuildingParts_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var model = new SmartArtDiagramModel { Layout = (SmartArtLayoutKind)999 };

        // Act
        Action act = () => _ = SmartArtXmlCodec.BuildParts(model);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試傳入非合法六碼十六進位 AccentColorHex 時，BuildParts 應拋出 ArgumentException。</summary>
    [TestMethod]
    public void Given_InvalidAccentColorHex_When_BuildingParts_Then_ThrowsArgumentException()
    {
        // Arrange
        var model = new SmartArtDiagramModel
        {
            Layout = SmartArtLayoutKind.BasicProcess,
            AccentColorHex = "ZZZZZZ"
        };

        // Act
        Action act = () => _ = SmartArtXmlCodec.BuildParts(model);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試傳入非 dataModel 根元素之 XML 給 SmartArtXmlCodec.ReadNodes 時，應拋出 InvalidDataException。</summary>
    [TestMethod]
    public void Given_WrongRootElementXml_When_ReadingSmartArtNodes_Then_ThrowsInvalidDataException()
    {
        // Arrange
        XDocument wrongDoc = XDocument.Parse("<notDataModel />");

        // Act
        Action act = () => _ = SmartArtXmlCodec.ReadNodes(wrongDoc);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    #endregion

    private static List<string> ValidateChartExMicrosoft365(XDocument chartExDoc)
    {
        string outerXml = chartExDoc.Root!.ToString(SaveOptions.DisableFormatting);
        var chartSpace = new ChartSpace(outerXml);
        var validator = new OpenXmlValidator(FileFormatVersions.Microsoft365);
        return validator.Validate(chartSpace)
            .Select(e => $"{e.ErrorType}: {e.Description} (Path: {e.Path?.XPath})")
            .ToList();
    }

    private static List<string> ValidateAllFiveSmartArtPartsOffice2021(SmartArtPackageParts parts)
    {
        var errors = new List<string>();
        errors.AddRange(ValidateElementOffice2021(new DataModelRoot(ToOuterXml(parts.DataXml))));
        errors.AddRange(ValidateElementOffice2021(new LayoutDefinition(ToOuterXml(parts.LayoutXml))));
        errors.AddRange(ValidateElementOffice2021(new ColorsDefinition(ToOuterXml(parts.ColorsXml))));
        errors.AddRange(ValidateElementOffice2021(new StyleDefinition(ToOuterXml(parts.QuickStyleXml))));
        errors.AddRange(ValidateElementOffice2021(new DspDrawing(ToOuterXml(parts.DrawingXml))));
        return errors;
    }

    private static List<string> ValidateElementOffice2021(OpenXmlElement element)
    {
        var validator = new OpenXmlValidator(FileFormatVersions.Office2021);
        return validator.Validate(element)
            .Select(e => $"{element.LocalName} | {e.ErrorType}: {e.Description} (Path: {e.Path?.XPath})")
            .ToList();
    }

    private static string ToOuterXml(string xmlDocument) =>
        XDocument.Parse(xmlDocument).Root!.ToString(SaveOptions.DisableFormatting);
}
