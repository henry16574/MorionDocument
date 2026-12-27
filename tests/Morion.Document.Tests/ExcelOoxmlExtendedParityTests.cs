using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class ExcelOoxmlExtendedParityTests
{
    private static readonly string[] PivotHeaders = ["Region", "Date", "Amount", "Cost"];
    private static readonly string[] ChartCategories = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly double[] ChartRevenue = [120.0, 150.0, 180.0, 210.0];
    private static readonly string[] WaterfallCategories = ["Start", "Growth", "Churn", "Net"];
    private static readonly double[] WaterfallValues = [100.0, 45.0, -15.0, 130.0];
    private static readonly int[] WaterfallSubtotals = [3];
    private static readonly string[] FunnelCategories = ["Leads", "Qualified", "Proposal", "Closed"];
    private static readonly double[] FunnelValues = [500.0, 260.0, 110.0, 48.0];
    private static readonly int[] SelectedSlicerIndices = [0, 2];
    private static readonly string[] ExpectedQueryFields = ["OrderId", "Customer", "Total"];

    #region Sparklines

    /// <summary>測試於工作表建立 Line、Column 與 WinLoss 三種走勢圖群組（含色彩、標記、日期軸、手動上下界與 RTL）時，應完整寫入、讀回並通過 Office 2021 與 Microsoft 365 驗證。</summary>
    [TestMethod]
    public void Given_LineColumnAndWinLossSparklineGroups_When_BuiltAndReadBack_Then_RoundTripsAllPropertiesWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("KPIs", ws => ws
                .AddHeaderRow("Metric", "Jan", "Feb", "Mar", "Trend", "Bars", "WinLoss")
                .AddRow("Sales", 10, 25, 18)
                .AddRow("Delta", 5, -3, 8)
                .AddSparklineGroup(g =>
                {
                    g.Type = ExcelSparklineType.Line;
                    g.DisplayEmptyCellsAs = ExcelSparklineEmptyCells.Span;
                    g.LineWeightPt = 1.25;
                    g.DateAxisRange = "KPIs!B1:D1";
                    g.ShowMarkers = true;
                    g.ShowHigh = true;
                    g.ShowLow = true;
                    g.ShowFirst = true;
                    g.ShowLast = true;
                    g.DisplayXAxis = true;
                    g.DisplayHidden = true;
                    g.RightToLeft = true;
                    g.ManualMin = 0.0;
                    g.ManualMax = 40.0;
                    g.SeriesColorHex = "1F4E79";
                    g.MarkersColorHex = "ED7D31";
                    g.HighColorHex = "00B050";
                    g.LowColorHex = "C00000";
                    g.FirstColorHex = "7030A0";
                    g.LastColorHex = "FFC000";
                    g.Add("KPIs!B2:D2", "E2");
                })
                .AddSparklineGroup(g =>
                {
                    g.Type = ExcelSparklineType.Column;
                    g.DisplayEmptyCellsAs = ExcelSparklineEmptyCells.Zero;
                    g.ShowNegative = true;
                    g.SeriesColorHex = "2E75B6";
                    g.NegativeColorHex = "FF0000";
                    g.Add("KPIs!B3:D3", "F3");
                })
                .AddSparklineGroup(g =>
                {
                    g.Type = ExcelSparklineType.WinLoss;
                    g.MinAxisType = ExcelSparklineAxisScale.Group;
                    g.MaxAxisType = ExcelSparklineAxisScale.Group;
                    g.Add("KPIs!B3:D3", "G3");
                }));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        List<string> m365Errors = ValidateMicrosoft365(bytes);

        // Assert
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.AreEqual(0, m365Errors.Count, string.Join(Environment.NewLine, m365Errors));
        IReadOnlyList<ExcelSparklineGroupReadInfo> groups = read["KPIs"].SparklineGroups;
        Assert.AreEqual(3, groups.Count);
        Assert.AreEqual(ExcelSparklineType.Line, groups[0].Type);
        Assert.AreEqual(ExcelSparklineEmptyCells.Span, groups[0].DisplayEmptyCellsAs);
        Assert.IsTrue(groups[0].IsDateAxis);
        Assert.AreEqual("KPIs!B1:D1", groups[0].DateAxisRange);
        Assert.IsTrue(groups[0].ShowMarkers);
        Assert.IsTrue(groups[0].ShowHigh);
        Assert.IsTrue(groups[0].ShowLow);
        Assert.IsTrue(groups[0].RightToLeft);
        Assert.AreEqual(0.0, groups[0].ManualMin);
        Assert.AreEqual(40.0, groups[0].ManualMax);
        Assert.AreEqual(ExcelSparklineAxisScale.Custom, groups[0].MinAxisType);
        Assert.AreEqual("E2", groups[0].Items[0].LocationRef);
        Assert.AreEqual(ExcelSparklineType.Column, groups[1].Type);
        Assert.AreEqual(ExcelSparklineEmptyCells.Zero, groups[1].DisplayEmptyCellsAs);
        Assert.IsTrue(groups[1].ShowNegative);
        Assert.AreEqual(ExcelSparklineType.WinLoss, groups[2].Type);
        Assert.AreEqual(ExcelSparklineAxisScale.Group, groups[2].MinAxisType);
    }

    /// <summary>測試透過 WorkbookTemplateEditor 新增與移除走勢圖群組時，應正確更新工作表 extLst 並通過驗證。</summary>
    [TestMethod]
    public void Given_ExistingWorkbook_When_AddAndRemoveSparklineGroupsViaTemplateEditor_Then_MutatesCleanlyWithZeroSdkErrors()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Metrics", ws => ws.AddRow(10, 20, 30))
            .ToBytes();

        // Act
        byte[] withSparkline = MorionDocument.EditWorkbook(baseXlsx)
            .AddSparklineGroup("Metrics", g =>
            {
                g.Type = ExcelSparklineType.Column;
                g.Add("Metrics!A1:C1", "D1");
            })
            .ToBytes();
        byte[] removed = MorionDocument.EditWorkbook(withSparkline)
            .RemoveSparklineGroups("Metrics")
            .ToBytes();

        // Assert
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(withSparkline, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(removed, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(1, WorkbookReader.Read(withSparkline)["Metrics"].SparklineGroups.Count);
        Assert.AreEqual(0, WorkbookReader.Read(removed)["Metrics"].SparklineGroups.Count);
    }

    /// <summary>測試當走勢圖群組未包含任何項目時，AddSparklineGroup 應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_EmptySparklineGroup_When_AddSparklineGroup_Then_ThrowsArgumentException()
    {
        // Arrange
        var emptyGroup = new ExcelSparklineGroupOptions { Type = ExcelSparklineType.Line };
        WorkbookBuilder wb = MorionDocument.CreateWorkbook();

        // Act
        Action act = () => wb.AddSheet("Sheet1", ws => ws.AddSparklineGroup(emptyGroup));

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region Slicers & Timelines

    /// <summary>測試於含樞紐分析表與 Excel 表格之活頁簿新增樞紐切片器、表格切片器與日期時間軸時，應完整寫入與讀回並通過驗證。</summary>
    [TestMethod]
    public void Given_PivotAndTableSlicersAndDateTimeline_When_BuiltAndReadBack_Then_RoundTripsWithZeroSdkErrors()
    {
        // Arrange
        DateTime selStart = new(2026, 2, 1);
        DateTime selEnd = new(2026, 4, 30);
        DateTime boundsStart = new(2026, 1, 1);
        DateTime boundsEnd = new(2026, 12, 31);

        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws => ws
                .AddHeaderRow(PivotHeaders)
                .AddRow("North", new DateTime(2026, 1, 15), 100.0, 60.0)
                .AddRow("South", new DateTime(2026, 3, 20), 200.0, 110.0)
                .AddRow("East", new DateTime(2026, 6, 10), 150.0, 80.0)
                .AddExcelTable("SalesTable", "A1:D4"))
            .AddSheet("Dashboard", ws => ws
                .AddPivotTable(pt => pt
                    .Name("SalesPivot")
                    .SourceSheet("Data", "A1:D4")
                    .TargetCell("A3")
                    .AddRowField("Region")
                    .AddValueField("Amount", PivotAggregation.Sum))
                .AddSlicer(s =>
                {
                    s.Name = "RegionSlicer";
                    s.Caption = "Filter Region";
                    s.SourceFieldName = "Region";
                    s.TargetKind = ExcelSlicerTargetKind.PivotTable;
                    s.TargetName = "SalesPivot";
                    s.ColumnCount = 2;
                    s.SortOrder = ExcelSlicerSortOrder.Descending;
                    s.CrossFilter = ExcelSlicerCrossFilter.ShowItemsWithNoData;
                    s.TotalItemCount = 3;
                    s.SelectedItemIndices.AddRange(SelectedSlicerIndices);
                })
                .AddSlicer(s =>
                {
                    s.Name = "TableRegionSlicer";
                    s.Caption = "Table Region";
                    s.SourceFieldName = "Region";
                    s.TargetKind = ExcelSlicerTargetKind.Table;
                    s.TargetName = "SalesTable";
                    s.TableColumnIndex1Based = 1;
                    s.CrossFilter = ExcelSlicerCrossFilter.ShowItemsWithDataAtTop;
                })
                .AddTimeline(t =>
                {
                    t.Name = "DateTimeline";
                    t.Caption = "Order Date";
                    t.SourceFieldName = "Date";
                    t.TargetPivotTableName = "SalesPivot";
                    t.Level = ExcelTimelineLevel.Quarters;
                    t.SelectionLevel = ExcelTimelineLevel.Months;
                    t.SelectionStartDate = selStart;
                    t.SelectionEndDate = selEnd;
                    t.BoundsStartDate = boundsStart;
                    t.BoundsEndDate = boundsEnd;
                }));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        List<string> m365Errors = ValidateMicrosoft365(bytes);

        // Assert
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.AreEqual(0, m365Errors.Count, string.Join(Environment.NewLine, m365Errors));
        IReadOnlyList<ExcelSlicerReadInfo> slicers = read["Dashboard"].Slicers;
        Assert.AreEqual(2, slicers.Count);
        Assert.AreEqual(ExcelSlicerTargetKind.PivotTable, slicers[0].TargetKind);
        Assert.AreEqual("RegionSlicer", slicers[0].Name);
        Assert.AreEqual("Region", slicers[0].SourceFieldName);
        Assert.AreEqual(2, slicers[0].ColumnCount);
        Assert.AreEqual(ExcelSlicerSortOrder.Descending, slicers[0].SortOrder);
        Assert.AreEqual(ExcelSlicerCrossFilter.ShowItemsWithNoData, slicers[0].CrossFilter);
        CollectionAssert.AreEqual(SelectedSlicerIndices, slicers[0].SelectedItemIndices.ToArray());
        Assert.AreEqual(ExcelSlicerTargetKind.Table, slicers[1].TargetKind);
        Assert.AreEqual(1, slicers[1].TableId);
        Assert.AreEqual(1, slicers[1].TableColumnIndex1Based);

        IReadOnlyList<ExcelTimelineReadInfo> timelines = read["Dashboard"].Timelines;
        Assert.AreEqual(1, timelines.Count);
        Assert.AreEqual("DateTimeline", timelines[0].Name);
        Assert.AreEqual("Date", timelines[0].SourceFieldName);
        Assert.AreEqual(ExcelTimelineLevel.Quarters, timelines[0].Level);
        Assert.AreEqual(ExcelTimelineLevel.Months, timelines[0].SelectionLevel);
        Assert.AreEqual(selStart, timelines[0].SelectionStartDate);
        Assert.AreEqual(selEnd, timelines[0].SelectionEndDate);
        Assert.AreEqual(boundsStart, timelines[0].BoundsStartDate);
        Assert.AreEqual(boundsEnd, timelines[0].BoundsEndDate);
    }

    /// <summary>測試當切片器缺少 SourceFieldName 時，AddSlicer 應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_SlicerWithBlankSourceFieldName_When_AddSlicer_Then_ThrowsArgumentException()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook();

        // Act
        Action act = () => wb.AddSheet("Sheet1", ws => ws.AddSlicer(s => s.Name = "BadSlicer"));

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region Advanced PivotTables & Reader

    /// <summary>測試進階樞紐分析表涵蓋全部統計彙總、showDataAs、計算欄位、分組、排序與 Outline 版面時，應完整讀回 WorkbookReadData.PivotTables 並通過驗證。</summary>
    [TestMethod]
    public void Given_AdvancedPivotTableWithAllAggregationsShowDataAsCalculatedFieldsAndGrouping_When_BuiltAndReadBack_Then_RoundTripsCompletely()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Raw", ws => ws
                .AddHeaderRow(PivotHeaders)
                .AddRow("North", new DateTime(2026, 1, 10), 120.0, 50.0)
                .AddRow("South", new DateTime(2026, 2, 15), 240.0, 100.0)
                .AddRow("East", new DateTime(2026, 3, 20), 180.0, 90.0))
            .AddSheet("Analysis", ws => ws
                .AddPivotTable(pt => pt
                    .Name("EnterprisePivot")
                    .SourceSheet("Raw", "A1:D4")
                    .TargetCell("A3")
                    .Layout(PivotTableLayout.Outline)
                    .AddRowField("Region")
                    .AddColumnField("Date")
                    .ConfigureField("Region", f => f.SortOrder = PivotFieldSortOrder.Descending)
                    .ConfigureField("Date", f =>
                    {
                        f.GroupBy = PivotFieldGroupBy.Months;
                        f.GroupStartDate = new DateTime(2026, 1, 1);
                        f.GroupEndDate = new DateTime(2026, 12, 31);
                        f.GroupInterval = 1.0;
                    })
                    .AddValueField("Amount", PivotAggregation.CountNums, "Numeric Count", "#,##0", PivotShowDataAs.Normal)
                    .AddValueField("Amount", PivotAggregation.StdDev, "StdDev Amount", "#,##0.00", PivotShowDataAs.Normal)
                    .AddValueField("Amount", PivotAggregation.StdDevP, "StdDevP Amount", "#,##0.00", PivotShowDataAs.Normal)
                    .AddValueField("Amount", PivotAggregation.Var, "Var Amount", "#,##0.00", PivotShowDataAs.Normal)
                    .AddValueField("Amount", PivotAggregation.VarP, "VarP Amount", "#,##0.00", PivotShowDataAs.Normal)
                    .AddValueField("Amount", PivotAggregation.Product, "Product Amount", "#,##0", PivotShowDataAs.Normal)
                    .AddValueField("Amount", PivotAggregation.Sum, "% of Total", "0.0%", PivotShowDataAs.PercentOfTotal)
                    .AddValueField("Amount", PivotAggregation.Sum, "Running Total", "#,##0", PivotShowDataAs.RunningTotal, baseField: "Region")
                    .AddCalculatedField("Profit", "Amount - Cost", "$#,##0")));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        List<string> m365Errors = ValidateMicrosoft365(bytes);

        // Assert
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.AreEqual(0, m365Errors.Count, string.Join(Environment.NewLine, m365Errors));
        Assert.AreEqual(1, read.PivotTables.Count);
        ExcelPivotTableReadInfo pt = read.PivotTables[0];
        Assert.AreEqual("EnterprisePivot", pt.Name);
        Assert.AreEqual("Analysis", pt.SheetName);
        Assert.AreEqual("Raw", pt.SourceSheetName);
        Assert.AreEqual("A1:D4", pt.SourceRangeRef);
        Assert.AreEqual(PivotTableLayout.Outline, pt.Layout);
        Assert.AreEqual(3, pt.RecordCount);
        Assert.AreEqual(1, pt.CalculatedFields.Count);
        Assert.AreEqual("Profit", pt.CalculatedFields[0].Name);
        Assert.AreEqual("Amount - Cost", pt.CalculatedFields[0].Formula);
        Assert.AreEqual(9, pt.DataFields.Count);
        Assert.AreEqual(PivotAggregation.CountNums, pt.DataFields[0].Aggregation);
        Assert.AreEqual(PivotAggregation.StdDev, pt.DataFields[1].Aggregation);
        Assert.AreEqual(PivotAggregation.StdDevP, pt.DataFields[2].Aggregation);
        Assert.AreEqual(PivotAggregation.Var, pt.DataFields[3].Aggregation);
        Assert.AreEqual(PivotAggregation.VarP, pt.DataFields[4].Aggregation);
        Assert.AreEqual(PivotAggregation.Product, pt.DataFields[5].Aggregation);
        Assert.AreEqual(PivotShowDataAs.PercentOfTotal, pt.DataFields[6].ShowDataAs);
        Assert.AreEqual(PivotShowDataAs.RunningTotal, pt.DataFields[7].ShowDataAs);
        Assert.AreEqual(PivotFieldSortOrder.Descending, pt.Fields[0].SortOrder);
        Assert.AreEqual(PivotFieldGroupBy.Months, pt.Fields[1].GroupBy);
    }

    /// <summary>測試當計算欄位公式為空時，AddCalculatedField 應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_BlankCalculatedFieldFormula_When_AddCalculatedField_Then_ThrowsArgumentException()
    {
        // Arrange
        var pt = new PivotTableBuilder();

        // Act
        Action act = () => pt.AddCalculatedField("Margin", "   ");

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region Drawings, Shapes, Connectors, Groups & Anchors

    /// <summary>測試工作表寫入 Shape、Connector、Group 與 twoCell/oneCell/absolute 錨點（含 editAs 與 colOff/rowOff）時，應完整讀回並通過驗證。</summary>
    [TestMethod]
    public void Given_ShapesConnectorsGroupsAndAllAnchorTypes_When_BuiltAndReadBack_Then_RoundTripsGeometryAnchorsAndOffsets()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Diagram", ws => ws
                .AddShape(s =>
                {
                    s.Name = "StartBox";
                    s.PresetGeometry = "roundRect";
                    s.Text = "Start Process";
                    s.FillColorHex = "4472C4";
                    s.OutlineColorHex = "2F5597";
                    s.Bold = true;
                    s.Anchor = SpreadsheetDrawingAnchor.TwoCell(
                        "B2", "D5",
                        fromColOffEmu: 95250, fromRowOffEmu: 47625,
                        toColOffEmu: 120000, toRowOffEmu: 60000,
                        editAs: SpreadsheetTwoCellEditAs.OneCell);
                })
                .AddConnector(c =>
                {
                    c.Name = "FlowArrow";
                    c.PresetGeometry = "straightConnector1";
                    c.LineColorHex = "C00000";
                    c.HeadArrow = true;
                    c.TailArrow = true;
                    c.Anchor = SpreadsheetDrawingAnchor.OneCell("E3", 120, 24, fromColOffEmu: 19050, fromRowOffEmu: 38100);
                })
                .AddShapeGroup(g =>
                {
                    g.Name = "BadgeGroup";
                    g.Anchor = SpreadsheetDrawingAnchor.Absolute(914400, 1828800, 2743200, 914400);
                    g.AddShape(s =>
                    {
                        s.Name = "InnerRect";
                        s.PresetGeometry = "rect";
                        s.Text = "Node A";
                        s.GroupOffsetXEmu = 0;
                        s.GroupOffsetYEmu = 0;
                        s.GroupWidthEmu = 914400;
                        s.GroupHeightEmu = 457200;
                    });
                    g.AddConnector(c =>
                    {
                        c.Name = "InnerLink";
                        c.GroupOffsetXEmu = 914400;
                        c.GroupOffsetYEmu = 228600;
                        c.GroupWidthEmu = 457200;
                        c.GroupHeightEmu = 0;
                    });
                }));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        List<string> m365Errors = ValidateMicrosoft365(bytes);

        // Assert
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.AreEqual(0, m365Errors.Count, string.Join(Environment.NewLine, m365Errors));
        IReadOnlyList<SpreadsheetDrawingReadItem> drawings = read["Diagram"].Drawings;
        Assert.AreEqual(3, drawings.Count);
        Assert.AreEqual(SpreadsheetDrawingItemKind.Shape, drawings[0].Kind);
        Assert.AreEqual("roundRect", drawings[0].PresetGeometry);
        Assert.AreEqual("Start Process", drawings[0].Text);
        Assert.AreEqual("4472C4", drawings[0].FillColorHex);
        Assert.AreEqual(SpreadsheetAnchorKind.TwoCell, drawings[0].AnchorKind);
        Assert.AreEqual(SpreadsheetTwoCellEditAs.OneCell, drawings[0].EditAs);
        Assert.AreEqual(95250L, drawings[0].FromColOffEmu);
        Assert.AreEqual(47625L, drawings[0].FromRowOffEmu);
        Assert.AreEqual(SpreadsheetDrawingItemKind.Connector, drawings[1].Kind);
        Assert.AreEqual(SpreadsheetAnchorKind.OneCell, drawings[1].AnchorKind);
        Assert.IsTrue(drawings[1].HasHeadArrow);
        Assert.IsTrue(drawings[1].HasTailArrow);
        Assert.AreEqual(SpreadsheetDrawingItemKind.Group, drawings[2].Kind);
        Assert.AreEqual(SpreadsheetAnchorKind.Absolute, drawings[2].AnchorKind);
        Assert.AreEqual(914400L, drawings[2].PosXEmu);
        Assert.AreEqual(2, drawings[2].Children.Count);
        Assert.AreEqual("InnerRect", drawings[2].Children[0].Name);
        Assert.AreEqual("InnerLink", drawings[2].Children[1].Name);
    }

    /// <summary>測試透過 WorkbookTemplateEditor 新增圖形與連接線至既有工作表時，應保留既有儲存格並通過驗證。</summary>
    [TestMethod]
    public void Given_ExistingWorkbook_When_AddShapeAndConnectorViaTemplateEditor_Then_AppendsDrawingsWithZeroSdkErrors()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Board", ws => ws.Cell("A1", c => c.Text("Header")))
            .ToBytes();

        // Act
        byte[] edited = MorionDocument.EditWorkbook(baseXlsx)
            .AddShape("Board", s => { s.Name = "Callout"; s.Text = "Reviewed"; s.PresetGeometry = "ellipse"; })
            .AddConnector("Board", c => { c.Name = "Pointer"; c.TailArrow = true; })
            .ToBytes();
        WorkbookReadData read = WorkbookReader.Read(edited);

        // Assert
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual("Header", read["Board"].GetCell("A1")?.AsString());
        Assert.AreEqual(2, read["Board"].Drawings.Count);
        Assert.AreEqual("Reviewed", read["Board"].Drawings[0].Text);
        Assert.AreEqual(SpreadsheetDrawingItemKind.Connector, read["Board"].Drawings[1].Kind);
    }

    #endregion

    #region Chartsheets, Chart V2 & Extended Charts (cx:*)

    /// <summary>測試工作表標準圖表、工作表擴充圖表（Waterfall）與獨立 Chartsheet（標準與 Funnel 擴充圖表）時，應完整透過 OoxmlChartReader 與 ExtendedChartXmlReader 讀回並通過驗證。</summary>
    [TestMethod]
    public void Given_WorksheetChartsExtendedChartsAndChartSheets_When_BuiltAndReadBack_Then_ReadsAllChartModelsWithZeroSdkErrors()
    {
        // Arrange
        var waterfall = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Waterfall,
            Title = "Cash Bridge",
            ShowLegend = true
        };
        waterfall.Series.Add(new ExtendedChartSeries
        {
            Name = "Bridge",
            Categories = WaterfallCategories,
            Values = WaterfallValues,
            SubtotalIndices = WaterfallSubtotals
        });

        var funnel = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Funnel,
            Title = "Sales Funnel",
            ShowLegend = false
        };
        funnel.Series.Add(new ExtendedChartSeries
        {
            Name = "Pipeline",
            Categories = FunnelCategories,
            Values = FunnelValues
        });

        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws => ws
                .AddHeaderRow("Quarter", "Revenue")
                .AddRow("Q1", 120.0)
                .AddRow("Q2", 150.0)
                .AddChart(c => c
                    .Type(ChartType.Column)
                    .Title("Quarterly Revenue")
                    .Categories(ChartCategories)
                    .AddSeries("Revenue", ChartRevenue), "D2", "J14")
                .AddExtendedChart(waterfall, "D16", "J28", "WaterfallChart"))
            .AddChartSheet("RevenueChartSheet", c => c
                .Type(ChartType.Line)
                .Title("Annual Trend")
                .Categories(ChartCategories)
                .AddSeries("Trend", ChartRevenue),
                cs => cs.TabColorHex = "00B050")
            .AddChartSheet("FunnelChartSheet", funnel);

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        List<string> m365Errors = ValidateMicrosoft365(bytes);

        // Assert
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.AreEqual(0, m365Errors.Count, string.Join(Environment.NewLine, m365Errors));
        Assert.AreEqual(1, read.Sheets.Count);
        Assert.AreEqual(1, read["Data"].Charts.Count);
        Assert.AreEqual("Quarterly Revenue", read["Data"].Charts[0].Title);
        Assert.AreEqual(1, read["Data"].ExtendedCharts.Count);
        Assert.AreEqual(ExtendedChartType.Waterfall, read["Data"].ExtendedCharts[0].ChartType);
        Assert.AreEqual("Cash Bridge", read["Data"].ExtendedCharts[0].Title);

        Assert.AreEqual(2, read.ChartSheets.Count);
        Assert.AreEqual("RevenueChartSheet", read.ChartSheets[0].Name);
        Assert.AreEqual("#00B050", read.ChartSheets[0].TabColorHex);
        Assert.IsNotNull(read.ChartSheets[0].Chart);
        Assert.AreEqual("Annual Trend", read.ChartSheets[0].Chart!.Title);
        Assert.AreEqual("FunnelChartSheet", read.ChartSheets[1].Name);
        Assert.IsNotNull(read.ChartSheets[1].ExtendedChart);
        Assert.AreEqual(ExtendedChartType.Funnel, read.ChartSheets[1].ExtendedChart!.ChartType);
        Assert.AreEqual("Sales Funnel", read.ChartSheets[1].ExtendedChart!.Title);
    }

    /// <summary>測試透過 WorkbookTemplateEditor 新增擴充圖表（Treemap）至既有工作表時，應正確讀回並通過驗證。</summary>
    [TestMethod]
    public void Given_ExistingWorkbook_When_AddExtendedChartViaTemplateEditor_Then_EmbedsAndReadsChartExWithZeroSdkErrors()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Portfolio", ws => ws.Cell("A1", c => c.Text("Assets")))
            .ToBytes();
        var treemap = new ExtendedChartModel
        {
            ChartType = ExtendedChartType.Treemap,
            Title = "Asset Allocation"
        };
        treemap.Series.Add(new ExtendedChartSeries
        {
            Name = "Allocation",
            Categories = ChartCategories,
            Values = ChartRevenue
        });

        // Act
        byte[] edited = MorionDocument.EditWorkbook(baseXlsx)
            .AddExtendedChart("Portfolio", treemap, "C2", "I14", "AllocationMap")
            .ToBytes();
        WorkbookReadData read = WorkbookReader.Read(edited);

        // Assert
        Assert.AreEqual(0, ValidateMicrosoft365(edited).Count);
        Assert.AreEqual(1, read["Portfolio"].ExtendedCharts.Count);
        Assert.AreEqual(ExtendedChartType.Treemap, read["Portfolio"].ExtendedCharts[0].ChartType);
        Assert.AreEqual("Asset Allocation", read["Portfolio"].ExtendedCharts[0].Title);
    }

    #endregion

    #region External Links, Formula Parser, Connections, QueryTables & Custom/Extended Properties

    /// <summary>測試公式解析器解析未加引號與加引號外部活頁簿參照（含 Windows 磁碟機路徑冒號）時，皆應成功解析且不得誤切 3D 冒號。</summary>
    [TestMethod]
    public void Given_ExternalWorkbookReferenceFormulas_When_Parsed_Then_ParsesUnquotedQuotedAndWindowsPathRefs()
    {
        // Arrange
        const string unquoted = "=[1]Sheet1!A1+SUM([1]Sheet1!A1:A3)";
        const string quoted = "='[Book1.xlsx]Q1 Sales'!B2*2";
        const string windowsPath = "='C:\\Reports\\[Book1.xlsx]Sheet1'!A1";

        // Act
        FormulaParseResult r1 = SpreadsheetFormulaParser.Parse(unquoted);
        FormulaParseResult r2 = SpreadsheetFormulaParser.Parse(quoted);
        FormulaParseResult r3 = SpreadsheetFormulaParser.Parse(windowsPath);

        // Assert
        Assert.IsTrue(r1.Success, r1.ErrorMessage);
        Assert.IsTrue(r2.Success, r2.ErrorMessage);
        Assert.IsTrue(r3.Success, r3.ErrorMessage);
        var pathCell = r3.Root as FormulaCellReferenceExpression;
        Assert.IsNotNull(pathCell);
        Assert.AreEqual(@"C:\Reports\[Book1.xlsx]Sheet1", pathCell!.StartSheet);
        Assert.IsNull(pathCell.EndSheet);
    }

    /// <summary>測試建立含外部活頁簿快取值之活頁簿並執行公式求值時，[1]Sheet1!A1 與 SUM([1]Sheet1!A1:A3) 應正確回傳快取計算結果，未載入連結則安全回傳 #REF!。</summary>
    [TestMethod]
    public void Given_WorkbookWithExternalLinksAndCachedCells_When_EvaluatedAndReadBack_Then_ResolvesCachedValuesAndReturnsRefForMissingLink()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddExternalLink(link =>
            {
                link.TargetPath = "Budget2026.xlsx";
                link.AddCachedCell("Sheet1", "A1", 10.0)
                    .AddCachedCell("Sheet1", "A2", 20.0)
                    .AddCachedCell("Sheet1", "A3", 30.0);
            })
            .AddSheet("Summary", ws => ws
                .Cell("A1", c => c.Formula("=[1]Sheet1!A1*2"))
                .Cell("A2", c => c.Formula("=SUM([1]Sheet1!A1:A3)"))
                .Cell("A3", c => c.Formula("='[Budget2026.xlsx]Sheet1'!A2+5"))
                .Cell("A4", c => c.Formula("=[2]MissingSheet!A1")));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> eval =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(read);
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.AreEqual(1, read.ExternalLinks.Count);
        Assert.AreEqual("Budget2026.xlsx", read.ExternalLinks[0].TargetPath);
        Assert.AreEqual(20.0, eval[("Summary", 1, 1)].NumberValue, 1e-9);
        Assert.AreEqual(60.0, eval[("Summary", 2, 1)].NumberValue, 1e-9);
        Assert.AreEqual(25.0, eval[("Summary", 3, 1)].NumberValue, 1e-9);
        Assert.AreEqual(FormulaValueKind.Error, eval[("Summary", 4, 1)].Kind);
        Assert.AreEqual(FormulaValue.RefError, eval[("Summary", 4, 1)].ErrorCode);
    }

    /// <summary>測試於活頁簿寫入外部資料連線（WebQuery、ODBC、TextFile）與工作表 QueryTable 時，應完整讀回並通過驗證。</summary>
    [TestMethod]
    public void Given_ConnectionsAndQueryTables_When_BuiltAndReadBack_Then_RoundTripsWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddConnection(c =>
            {
                c.Id = 1;
                c.Name = "OrdersWebFeed";
                c.Description = "Daily Orders API";
                c.Type = ExcelConnectionType.WebQuery;
                c.Url = "https://example.invalid/orders.json";
                c.RefreshOnLoad = true;
            })
            .AddConnection(c =>
            {
                c.Id = 2;
                c.Name = "WarehouseSql";
                c.Type = ExcelConnectionType.Odbc;
                c.ConnectionString = "DSN=Warehouse;";
                c.Command = "SELECT OrderId, Customer, Total FROM Orders";
            })
            .AddSheet("Feed", ws => ws
                .AddHeaderRow(ExpectedQueryFields)
                .AddQueryTable(qt =>
                {
                    qt.Name = "OrdersQuery";
                    qt.ConnectionId = 1;
                    qt.RefreshOnLoad = true;
                    qt.GrowShrinkType = "insertDelete";
                    qt.AddField("OrderId", tableColumnId: 1)
                      .AddField("Customer", tableColumnId: 2)
                      .AddField("Total", tableColumnId: 3, fillFormulas: true);
                }));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.AreEqual(2, read.Connections.Count);
        Assert.AreEqual("OrdersWebFeed", read.Connections[0].Name);
        Assert.AreEqual(ExcelConnectionType.WebQuery, read.Connections[0].Type);
        Assert.AreEqual("https://example.invalid/orders.json", read.Connections[0].Url);
        Assert.AreEqual("DSN=Warehouse;", read.Connections[1].ConnectionString);
        Assert.AreEqual(1, read["Feed"].QueryTables.Count);
        Assert.AreEqual("OrdersQuery", read["Feed"].QueryTables[0].Name);
        Assert.AreEqual(1, read["Feed"].QueryTables[0].ConnectionId);
        CollectionAssert.AreEqual(ExpectedQueryFields, read["Feed"].QueryTables[0].FieldNames.ToArray());
    }

    /// <summary>測試於 WorkbookBuilder 與 WorkbookTemplateEditor 讀寫 docProps/custom.xml 自訂屬性與 docProps/app.xml 延伸屬性時，應完整往返並通過驗證。</summary>
    [TestMethod]
    public void Given_CustomAndExtendedProperties_When_WrittenEditedAndReadBack_Then_RoundTripsAllVariantTypesWithZeroSdkErrors()
    {
        // Arrange
        DateTime releaseUtc = new(2026, 5, 15, 8, 30, 0, DateTimeKind.Utc);
        byte[] created = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m
                .Title("Financial Pack")
                .WithCompany("Morion Labs")
                .WithManager("Jane Doe")
                .WithTemplate("Quarterly.xltx")
                .WithHyperlinkBase("https://docs.example.invalid/")
                .AddCustomProperty("ProjectCode", "MRN-2026")
                .AddCustomProperty("FiscalYear", 2026)
                .AddCustomProperty("TargetMargin", 0.275)
                .AddCustomProperty("Audited", true)
                .AddCustomProperty("ReleaseDate", releaseUtc))
            .AddSheet("Sheet1", ws => ws.Cell("A1", c => c.Text("OK")))
            .ToBytes();

        // Act
        byte[] edited = MorionDocument.EditWorkbook(created)
            .SetCustomProperty("FiscalYear", 2027)
            .SetCustomProperty("Reviewer", "QA Team")
            .RemoveCustomProperty("Audited")
            .SetExtendedProperties(m => m.WithCompany("Morion Enterprise"))
            .AddExternalLink(l => l.TargetPath = "LinkedRef.xlsx")
            .AddConnection(c => { c.Name = "CsvImport"; c.Type = ExcelConnectionType.TextFile; c.SourceFile = "data.csv"; })
            .ToBytes();
        WorkbookReadData read = WorkbookReader.Read(edited);
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.IsNotNull(read.ExtendedProperties);
        Assert.AreEqual("Morion Enterprise", read.ExtendedProperties!.Company);
        Assert.AreEqual("Jane Doe", read.ExtendedProperties.Manager);
        Assert.AreEqual("Quarterly.xltx", read.ExtendedProperties.Template);
        Assert.AreEqual("https://docs.example.invalid/", read.ExtendedProperties.HyperlinkBase);

        Dictionary<string, DocumentCustomProperty> propMap =
            read.CustomProperties.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        Assert.AreEqual("MRN-2026", propMap["ProjectCode"].StringValue);
        Assert.AreEqual(2027, propMap["FiscalYear"].Int32Value);
        Assert.AreEqual(0.275, propMap["TargetMargin"].DoubleValue!.Value, 1e-9);
        Assert.AreEqual(releaseUtc, propMap["ReleaseDate"].DateTimeValue);
        Assert.AreEqual("QA Team", propMap["Reviewer"].StringValue);
        Assert.IsFalse(propMap.ContainsKey("Audited"));
        Assert.AreEqual(1, read.ExternalLinks.Count);
        Assert.AreEqual("LinkedRef.xlsx", read.ExternalLinks[0].TargetPath);
        Assert.AreEqual(1, read.Connections.Count);
        Assert.AreEqual("data.csv", read.Connections[0].SourceFile);
    }

    #endregion

    private static List<string> ValidateMicrosoft365(byte[] packageBytes)
    {
        using var ms = new MemoryStream(packageBytes);
        using SpreadsheetDocument doc = SpreadsheetDocument.Open(ms, false);
        var validator = new OpenXmlValidator(FileFormatVersions.Microsoft365);
        var errors = new List<string>();
        foreach (ValidationErrorInfo err in validator.Validate(doc))
        {
            errors.Add($"{err.Part?.Uri}: {err.ErrorType} - {err.Description} (Path: {err.Path?.XPath})");
        }

        return errors;
    }
}
