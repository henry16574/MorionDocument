using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;

namespace Morion.Document.Tests;

[TestClass]
public sealed class ChartXmlTests
{
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    private static readonly string[] QuarterlyCategories = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly double[] RevenueValues = [120.5, 145.0, 162.25, 190.0];
    private static readonly double[] CostValues = [80.0, 92.5, 98.0, 110.5];
    private static readonly string[] CustomPalette = ["#112233", "445566", "#abc"];
    private static readonly string[] ExpectedSliceColors = ["112233", "445566", "AABBCC", "112233"];

    /// <summary>
    /// 測試七種圖表類型皆能產生符合 ECMA-376 / Office 2021 嚴格 Schema 的 chartSpace XML 且零驗證錯誤。
    /// </summary>
    [TestMethod]
    [DataRow(ChartType.Column)]
    [DataRow(ChartType.StackedColumn)]
    [DataRow(ChartType.Bar)]
    [DataRow(ChartType.Line)]
    [DataRow(ChartType.Area)]
    [DataRow(ChartType.Pie)]
    [DataRow(ChartType.Doughnut)]
    public void Given_AllChartTypes_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors(ChartType chartType)
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(chartType)
            .Title($"Performance ({chartType})")
            .Categories(QuarterlyCategories)
            .AddSeries("Revenue", RevenueValues)
            .CategoryAxisTitle("Quarter")
            .ValueAxisTitle("USD (M)")
            .ShowDataLabels(show: true, showPercent: chartType is ChartType.Pie or ChartType.Doughnut)
            .Legend(ChartLegendPosition.Bottom);

        if (chartType is ChartType.Column or ChartType.StackedColumn or ChartType.Bar or ChartType.Line or ChartType.Area)
        {
            builder.AddSeries("Cost", CostValues);
        }

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartXmlWithOpenXmlSdk(doc);

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
    }

    /// <summary>
    /// 測試直條圖與堆疊直條圖應輸出正確的 barDir、grouping、gapWidth 與 overlap 節點。
    /// </summary>
    [TestMethod]
    public void Given_StackedColumnChart_When_BuildingXml_Then_EmitsStackedGroupingAndOverlap100()
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(ChartType.StackedColumn)
            .Categories(QuarterlyCategories)
            .AddSeries("Revenue", RevenueValues)
            .AddSeries("Cost", CostValues);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        XElement barChart = doc.Root!.Descendants(C + "barChart").Single();

        // Assert
        Assert.AreEqual("col", barChart.Element(C + "barDir")?.Attribute("val")?.Value);
        Assert.AreEqual("stacked", barChart.Element(C + "grouping")?.Attribute("val")?.Value);
        Assert.AreEqual("150", barChart.Element(C + "gapWidth")?.Attribute("val")?.Value);
        Assert.AreEqual("100", barChart.Element(C + "overlap")?.Attribute("val")?.Value);
        Assert.AreEqual("1", doc.Root.Element(C + "chart")?.Element(C + "autoTitleDeleted")?.Attribute("val")?.Value);
    }

    /// <summary>
    /// 測試橫條圖應將類別軸設為左側 (l) 並將數值軸設為底部 (b)。
    /// </summary>
    [TestMethod]
    public void Given_BarChart_When_BuildingXml_Then_SwapsCategoryAndValueAxisPositions()
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(ChartType.Bar)
            .Categories(QuarterlyCategories)
            .AddSeries("Revenue", RevenueValues)
            .CategoryAxisTitle("Region")
            .ValueAxisTitle("Sales");

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        XElement plotArea = doc.Root!.Descendants(C + "plotArea").Single();

        // Assert
        Assert.AreEqual("bar", plotArea.Element(C + "barChart")?.Element(C + "barDir")?.Attribute("val")?.Value);
        Assert.AreEqual("l", plotArea.Element(C + "catAx")?.Element(C + "axPos")?.Attribute("val")?.Value);
        Assert.AreEqual("b", plotArea.Element(C + "valAx")?.Element(C + "axPos")?.Attribute("val")?.Value);
    }

    /// <summary>
    /// 測試折線圖應輸出標準群組、線條描邊色彩、資料點標記與座標軸參考編號。
    /// </summary>
    [TestMethod]
    public void Given_LineChart_When_BuildingXml_Then_EmitsLineStrokeAndMarkers()
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(ChartType.Line)
            .Categories(QuarterlyCategories)
            .AddSeries("Trend", RevenueValues, colorHex: "#038387");

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        XElement lineChart = doc.Root!.Descendants(C + "lineChart").Single();
        XElement ser = lineChart.Element(C + "ser")!;

        // Assert
        Assert.AreEqual("standard", lineChart.Element(C + "grouping")?.Attribute("val")?.Value);
        Assert.AreEqual("1", lineChart.Element(C + "marker")?.Attribute("val")?.Value);
        Assert.AreEqual("038387", ser.Element(C + "spPr")?.Element(A + "ln")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val")?.Value);
        Assert.AreEqual("circle", ser.Element(C + "marker")?.Element(C + "symbol")?.Attribute("val")?.Value);
        Assert.AreEqual(2, lineChart.Elements(C + "axId").Count());
    }

    /// <summary>
    /// 測試面積圖應輸出填滿色與邊線色彩及座標軸設定。
    /// </summary>
    [TestMethod]
    public void Given_AreaChart_When_BuildingXml_Then_EmitsAreaFillAndAxes()
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(ChartType.Area)
            .Categories(QuarterlyCategories)
            .AddSeries("Volume", RevenueValues);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        XElement areaChart = doc.Root!.Descendants(C + "areaChart").Single();
        XElement ser = areaChart.Element(C + "ser")!;

        // Assert
        Assert.AreEqual("standard", areaChart.Element(C + "grouping")?.Attribute("val")?.Value);
        Assert.AreEqual("0F6CBD", ser.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val")?.Value);
        Assert.AreEqual(2, areaChart.Elements(C + "axId").Count());
    }

    /// <summary>
    /// 測試圓餅圖與甜甜圈圖不應包含座標軸，且應依切片產生 dPt 色彩並將洞口比例限制在 10 到 90 之間。
    /// </summary>
    [TestMethod]
    [DataRow(ChartType.Pie, 50, null)]
    [DataRow(ChartType.Doughnut, 5, "10")]
    [DataRow(ChartType.Doughnut, 95, "90")]
    [DataRow(ChartType.Doughnut, 65, "65")]
    public void Given_RadialChart_When_BuildingXml_Then_OmitsAxesAndAppliesSliceColorsAndHoleSize(
        ChartType chartType,
        int requestedHolePercent,
        string? expectedHoleAttr)
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(chartType)
            .Categories(QuarterlyCategories)
            .AddSeries("Share", RevenueValues)
            .Palette(CustomPalette)
            .HoleSizePercent(requestedHolePercent);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        XElement plotArea = doc.Root!.Descendants(C + "plotArea").Single();
        XElement radialEl = plotArea.Element(C + (chartType == ChartType.Doughnut ? "doughnutChart" : "pieChart"))!;
        List<string?> sliceColors = radialEl.Element(C + "ser")!
            .Elements(C + "dPt")
            .Select(dp => dp.Element(C + "spPr")?.Element(A + "solidFill")?.Element(A + "srgbClr")?.Attribute("val")?.Value)
            .ToList();

        // Assert
        Assert.AreEqual(0, radialEl.Elements(C + "axId").Count());
        Assert.IsNull(plotArea.Element(C + "catAx"));
        Assert.IsNull(plotArea.Element(C + "valAx"));
        Assert.AreEqual("1", radialEl.Element(C + "varyColors")?.Attribute("val")?.Value);
        CollectionAssert.AreEqual(ExpectedSliceColors, sliceColors);
        Assert.AreEqual(expectedHoleAttr, radialEl.Element(C + "holeSize")?.Attribute("val")?.Value);
    }

    /// <summary>
    /// 測試綁定 Excel 儲存格範圍公式時應輸出 strRef/numRef 與快取資料，並移除前導等號與通過 Office 2021 驗證。
    /// </summary>
    [TestMethod]
    public void Given_FormulaBoundSeriesAndCategories_When_BuildingXml_Then_EmitsRefsWithCachesAndValidatesCleanly()
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(ChartType.Column)
            .Title("Sales\u0001 Overview")
            .Categories(QuarterlyCategories)
            .CategoryFormula("='Sales'!$A$2:$A$5")
            .AddSeries(
                "Revenue",
                RevenueValues,
                valuesFormulaRef: "='Sales'!$B$2:$B$5",
                nameFormulaRef: "'Sales'!$B$1");

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartXmlWithOpenXmlSdk(doc);
        XElement ser = doc.Root!.Descendants(C + "ser").Single();

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual("'Sales'!$B$1", ser.Element(C + "tx")?.Element(C + "strRef")?.Element(C + "f")?.Value);
        Assert.AreEqual("'Sales'!$A$2:$A$5", ser.Element(C + "cat")?.Element(C + "strRef")?.Element(C + "f")?.Value);
        Assert.AreEqual("4", ser.Element(C + "cat")?.Element(C + "strRef")?.Element(C + "strCache")?.Element(C + "ptCount")?.Attribute("val")?.Value);
        Assert.AreEqual("'Sales'!$B$2:$B$5", ser.Element(C + "val")?.Element(C + "numRef")?.Element(C + "f")?.Value);
        Assert.AreEqual("4", ser.Element(C + "val")?.Element(C + "numRef")?.Element(C + "numCache")?.Element(C + "ptCount")?.Attribute("val")?.Value);
        Assert.AreEqual("Sales Overview", doc.Root.Descendants(A + "t").First().Value);
    }

    /// <summary>
    /// 測試未提供公式時應使用內嵌 strLit、numLit 與 tx/v，並正確套用資料標籤開關。
    /// </summary>
    [TestMethod]
    public void Given_InlineLiteralsAndDataLabels_When_BuildingXml_Then_EmitsInlineContainersAndLabelFlags()
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(ChartType.Pie)
            .Categories(QuarterlyCategories)
            .AddSeries("Distribution", RevenueValues)
            .ShowDataLabels(show: true, showPercent: true);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        XElement pieChart = doc.Root!.Descendants(C + "pieChart").Single();
        XElement ser = pieChart.Element(C + "ser")!;
        XElement dLbls = pieChart.Element(C + "dLbls")!;

        // Assert
        Assert.AreEqual("Distribution", ser.Element(C + "tx")?.Element(C + "v")?.Value);
        Assert.IsNotNull(ser.Element(C + "cat")?.Element(C + "strLit"));
        Assert.IsNotNull(ser.Element(C + "val")?.Element(C + "numLit"));
        Assert.AreEqual("1", dLbls.Element(C + "showVal")?.Attribute("val")?.Value);
        Assert.AreEqual("1", dLbls.Element(C + "showPercent")?.Attribute("val")?.Value);
    }

    /// <summary>
    /// 測試所有圖例位置選項（含 None 隱藏圖例）皆能輸出正確 XML 並通過 Office 2021 驗證。
    /// </summary>
    [TestMethod]
    [DataRow(ChartLegendPosition.Bottom, "b")]
    [DataRow(ChartLegendPosition.Top, "t")]
    [DataRow(ChartLegendPosition.Left, "l")]
    [DataRow(ChartLegendPosition.Right, "r")]
    [DataRow(ChartLegendPosition.None, null)]
    public void Given_LegendPosition_When_BuildingXml_Then_EmitsExpectedLegendElement(
        ChartLegendPosition position,
        string? expectedPosCode)
    {
        // Arrange
        var builder = new ChartBuilder()
            .Type(ChartType.Column)
            .Categories(QuarterlyCategories)
            .AddSeries("Revenue", RevenueValues)
            .Legend(position);

        // Act
        XDocument doc = ChartXmlWriter.BuildChartSpaceXml(builder);
        List<string> errors = ValidateChartXmlWithOpenXmlSdk(doc);
        XElement? legend = doc.Root!.Element(C + "chart")?.Element(C + "legend");

        // Assert
        Assert.AreEqual(0, errors.Count, string.Join(Environment.NewLine, errors));
        Assert.AreEqual(expectedPosCode, legend?.Element(C + "legendPos")?.Attribute("val")?.Value);
        Assert.AreEqual(C.NamespaceName, doc.Root.Attribute(XNamespace.Xmlns + "c")?.Value);
        Assert.AreEqual(A.NamespaceName, doc.Root.Attribute(XNamespace.Xmlns + "a")?.Value);
        Assert.AreEqual(R.NamespaceName, doc.Root.Attribute(XNamespace.Xmlns + "r")?.Value);
    }

    private static List<string> ValidateChartXmlWithOpenXmlSdk(XDocument doc)
    {
        using var ms = new MemoryStream();
        using (var pkg = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            WorkbookPart wbPart = pkg.AddWorkbookPart();
            wbPart.Workbook = new DocumentFormat.OpenXml.Spreadsheet.Workbook();
            WorksheetPart wsPart = wbPart.AddNewPart<WorksheetPart>();
            wsPart.Worksheet = new DocumentFormat.OpenXml.Spreadsheet.Worksheet(
                new DocumentFormat.OpenXml.Spreadsheet.SheetData());
            DrawingsPart drawingsPart = wsPart.AddNewPart<DrawingsPart>();
            ChartPart chartPart = drawingsPart.AddNewPart<ChartPart>();

            using var xmlStream = new MemoryStream();
            doc.Save(xmlStream);
            xmlStream.Position = 0;
            chartPart.FeedData(xmlStream);

            var validator = new OpenXmlValidator(FileFormatVersions.Office2021);
            return validator
                .Validate(chartPart)
                .Select(e => $"{e.ErrorType}: {e.Description} ({e.Path?.XPath})")
                .ToList();
        }
    }
}
