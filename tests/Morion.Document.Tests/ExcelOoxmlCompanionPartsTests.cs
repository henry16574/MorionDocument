using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Diagrams;
using Morion.Document.Merge;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class ExcelOoxmlCompanionPartsTests
{
    private static readonly string[] PivotHeaders = ["Region", "Category", "Sales"];
    private static readonly string[] ChartCategories = ["Q1", "Q2", "Q3", "Q4"];
    private static readonly double[] ChartSeriesA = [120.0, 155.0, 190.0, 230.0];
    private static readonly double[] ChartSeriesB = [80.0, 110.0, 145.0, 175.0];
    private static readonly string[] OfPieCategories = ["North", "South", "East", "West", "Other"];
    private static readonly double[] OfPieValues = [45.0, 28.0, 15.0, 7.0, 5.0];
    private static readonly byte[] MinimalPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4,
        0x89, 0x00, 0x00, 0x00, 0x0A, 0x49, 0x44, 0x41, 0x54, 0x78, 0x9C, 0x63, 0x00, 0x01, 0x00, 0x00,
        0x05, 0x00, 0x01, 0x0D, 0x0A, 0x2D, 0xB4, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE,
        0x42, 0x60, 0x82
    ];
    private static readonly byte[] SamplePrinterDevMode = [0x4D, 0x52, 0x4E, 0x50, 0x01, 0x00, 0x08, 0x00, 0xAA, 0xBB, 0xCC, 0xDD];
    private static readonly byte[] SampleOlePayload = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0x00, 0x01, 0x02, 0x03];

    #region 7x RdRichValue* Parts & Combined metadata.xml

    /// <summary>測試建立完整 7+1 個 RdRichValue* 離線組件、離線圖片與動態陣列公式並存於 xl/metadata.xml 時，應完整往返讀取且通過 Office 2021 與 Microsoft 365 驗證。</summary>
    [TestMethod]
    public void Given_AllRdRichValuePartsOfflineImageAndDynamicArray_When_BuiltAndReadBack_Then_RoundTripsAllPartsWithZeroSdkErrors()
    {
        // Arrange
        int stockVm = 0;
        int imgVm = 0;
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .WithRichData(rd =>
            {
                int arrIdx = rd.AddArray(1, 2, [new ExcelRichArrayItem("101.5", ExcelRichArrayValueType.Double), new ExcelRichArrayItem("104.2", ExcelRichArrayValueType.Double)]);
                int spbStruct = rd.AddSupportingPropertyBagStructure(new ExcelSupportingPropertyBagKeyDefinition("Provider", ExcelSupportingPropertyBagValueType.String));
                int spbIdx = rd.AddSupportingPropertyBag(spbStruct, "OfflineCatalog");
                rd.AddTypeInfo("_stockRecord", new ExcelRichValueTypeKeyFlags("Ticker", [new ExcelRichValueTypeFlag("ShowInDotNotation", true)]));
                int propIdx = rd.AddRichStyleProperty("CardBadge", ExcelRichStylePropertyType.String);
                var richStyle = new ExcelRichStyleDefinition { NumberFormatCode = "$#,##0.00", FillColorHex = "E8F4FD", FontColorHex = "1F4E79", Bold = true };
                richStyle.PropertyValues.Add((propIdx, "Equity"));
                rd.AddRichStyle(richStyle);

                stockVm = rd.AddKeyValueRecord(
                    "_stockRecord",
                    [
                        ("Ticker", ExcelRichValueKeyType.String, "MRN"),
                        ("Price", ExcelRichValueKeyType.Double, "142.75"),
                        ("History", ExcelRichValueKeyType.ArrayRef, arrIdx.ToString(CultureInfo.InvariantCulture)),
                        ("_spb", ExcelRichValueKeyType.SupportingPropertyBagRef, spbIdx.ToString(CultureInfo.InvariantCulture))
                    ],
                    fallbackValue: "MRN");
                imgVm = rd.AddOfflineImageRecord("urn:morion:offline:badge", MinimalPng, "Badge");
            })
            .AddSheet("RichData", ws => ws
                .AddHeaderRow("Entity", "Image", "Spill")
                .Cell("A2", c => c.Text("MRN").WithRichValue(stockVm))
                .Cell("B2", c => c.Text("Badge").WithRichValue(imgVm))
                .Cell("C2", c => c.Formula("SEQUENCE(2)").DynamicArray()));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        HashSet<string> entries = ListZipEntries(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        Assert.IsTrue(entries.Contains("xl/metadata.xml"));
        Assert.IsTrue(entries.Contains("xl/richData/rdrichvalue.xml"));
        Assert.IsTrue(entries.Contains("xl/richData/rdrichvaluestructure.xml"));
        Assert.IsTrue(entries.Contains("xl/richData/rdRichValueTypes.xml"));
        Assert.IsTrue(entries.Contains("xl/richData/rdarray.xml"));
        Assert.IsTrue(entries.Contains("xl/richData/rdsupportingpropertybag.xml"));
        Assert.IsTrue(entries.Contains("xl/richData/rdsupportingpropertybagstructure.xml"));
        Assert.IsTrue(entries.Contains("xl/richData/richStyles.xml"));
        Assert.IsTrue(entries.Contains("xl/richData/rdRichValueWebImage.xml"));
        Assert.IsNotNull(read.RichData);
        Assert.AreEqual(2, read.RichData!.Records.Count);
        Assert.AreEqual("_stockRecord", read.RichData.Records[0].TypeName);
        Assert.AreEqual("MRN", read.RichData.Records[0].FieldsByName["Ticker"]);
        Assert.AreEqual("142.75", read.RichData.Records[0].FieldsByName["Price"]);
        Assert.AreEqual(1, read.RichData.Types.Count);
        Assert.AreEqual(1, read.RichData.Arrays.Count);
        Assert.AreEqual(2, read.RichData.SupportingPropertyBags.Count);
        Assert.AreEqual(1, read.RichData.RichStyles.Count);
        Assert.AreEqual(1, read.RichData.WebImages.Count);
        CollectionAssert.AreEqual(MinimalPng, read.RichData.WebImages[0].ImageBytes);

        WorksheetReadData sheet = read["RichData"];
        Assert.AreEqual(0, sheet.GetCell("A2")!.RichValueIndex);
        Assert.AreEqual(1, sheet.GetCell("B2")!.RichValueIndex);
        Assert.IsTrue(sheet.GetCell("C2")!.IsDynamicArray);
        CollectionAssert.Contains(sheet.DynamicArrayCells.ToList(), "C2");
        Assert.AreEqual(2, sheet.RichValueCells.Count);
    }

    /// <summary>測試 AddKeyValueRecord 傳入空欄位清單時，應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_EmptyRichValueFields_When_AddKeyValueRecord_Then_ThrowsArgumentException()
    {
        // Arrange
        var store = new ExcelRichDataStoreOptions();
        var emptyFields = Array.Empty<(string Key, ExcelRichValueKeyType Type, string Value)>();

        // Act
        Action act = () => store.AddKeyValueRecord("_empty", emptyFields);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region Remaining Offline Non-Macro Excel Parts

    /// <summary>測試 CustomXmlMappingsPart（xl/xmlMaps.xml）與 SingleCellTablePart（xl/tables/tableSingleCells1.xml）的寫入、讀回與雙版本驗證。</summary>
    [TestMethod]
    public void Given_XmlMappingsAndSingleCellTable_When_BuiltAndReadBack_Then_RoundTripsSchemasMapsAndBindingsWithZeroSdkErrors()
    {
        // Arrange
        const string xsd = "<xsd:schema xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\"><xsd:element name=\"Invoice\"><xsd:complexType><xsd:sequence><xsd:element name=\"InvoiceNo\" type=\"xsd:string\"/><xsd:element name=\"Amount\" type=\"xsd:decimal\"/></xsd:sequence></xsd:complexType></xsd:element></xsd:schema>";
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .WithXmlMappings(xm => xm.AddSchema("Schema1", xsd).AddMap(1, "Invoice_Map", "Invoice", "Schema1"))
            .AddSheet("Mapped", ws => ws
                .AddHeaderRow("Field", "Value")
                .AddRow("InvoiceNo", "INV-2026-01")
                .AddRow("Amount", 1250.50)
                .AddSingleCellTableEntry(sc => { sc.Id = 1; sc.CellRef = "B2"; sc.UniqueName = "InvoiceNo"; sc.MapId = 1; sc.XPath = "/Invoice/InvoiceNo"; sc.XmlDataType = "string"; })
                .AddSingleCellTableEntry(sc => { sc.Id = 2; sc.CellRef = "B3"; sc.UniqueName = "Amount"; sc.MapId = 1; sc.XPath = "/Invoice/Amount"; sc.XmlDataType = "decimal"; }));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        Assert.IsNotNull(read.XmlMaps);
        Assert.AreEqual(1, read.XmlMaps!.Schemas.Count);
        Assert.AreEqual("Schema1", read.XmlMaps.Schemas[0].Id);
        Assert.AreEqual("Invoice_Map", read.XmlMaps.Maps[0].Name);
        Assert.AreEqual(2, read["Mapped"].SingleCellTables.Count);
        Assert.AreEqual("/Invoice/InvoiceNo", read["Mapped"].SingleCellTables[0].XPath);
        Assert.AreEqual("decimal", read["Mapped"].SingleCellTables[1].XmlDataType);
    }

    /// <summary>測試 WorksheetSortMapPart（xl/sortMap1.xml）同時包含列與欄排序對應時，應正確往返讀取且通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_WorksheetSortMapWithRowAndColumnMappings_When_BuiltAndReadBack_Then_RoundTripsSortMapWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Sorted", ws => ws
                .AddHeaderRow("Item", "Score").AddRow("Alpha", 90).AddRow("Beta", 75)
                .WithSortMap(sm =>
                {
                    sm.RowRef = "A2:B3";
                    sm.AddRowMapping(2, 3).AddRowMapping(3, 2);
                    sm.ColumnRef = "A1:B3";
                    sm.AddColumnMapping(1, 2).AddColumnMapping(2, 1);
                }));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        ExcelWorksheetSortMapReadInfo? sortMap = read["Sorted"].SortMap;
        Assert.IsNotNull(sortMap);
        Assert.AreEqual("A2:B3", sortMap!.RowRef);
        Assert.AreEqual(2, sortMap.RowMappings.Count);
        Assert.AreEqual(new ExcelSortMapEntry(2, 3), sortMap.RowMappings[0]);
        Assert.AreEqual("A1:B3", sortMap.ColumnRef);
        Assert.AreEqual(2, sortMap.ColumnMappings.Count);
    }

    /// <summary>測試 VolatileDependenciesPart（xl/volatileDependencies.xml）包含 RealTimeData 主題及參照時，應正確往返讀取且通過驗證。</summary>
    [TestMethod]
    public void Given_VolatileDependenciesRealTimeData_When_BuiltAndReadBack_Then_RoundTripsTopicsAndRefsWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .WithVolatileDependencies(vd =>
            {
                var rtdType = new ExcelVolatileTypeOptions { Type = ExcelVolatileDependencyType.RealTimeData };
                var main = new ExcelVolatileMainOptions { First = "OfflineFeed.RTD" };
                var topic = new ExcelVolatileTopicOptions { ValueType = ExcelVolatileTopicValueType.Number, Value = "42.5" };
                topic.Subtopics.Add("QUOTE");
                topic.Subtopics.Add("MRN");
                topic.References.Add(new ExcelVolatileTopicRef("B2", 1));
                main.Topics.Add(topic);
                rtdType.Mains.Add(main);
                vd.Types.Add(rtdType);
            })
            .AddSheet("Quotes", ws => ws.AddHeaderRow("Symbol", "Last").AddRow("MRN", 42.5));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        Assert.IsNotNull(read.VolatileDependencies);
        Assert.AreEqual(ExcelVolatileDependencyType.RealTimeData, read.VolatileDependencies!.Types[0].Type);
        Assert.AreEqual("OfflineFeed.RTD", read.VolatileDependencies.Types[0].Mains[0].First);
        Assert.AreEqual("42.5", read.VolatileDependencies.Types[0].Mains[0].Topics[0].Value);
        Assert.AreEqual("B2", read.VolatileDependencies.Types[0].Mains[0].Topics[0].References[0].CellRef);
    }

    /// <summary>測試 NamedSheetViewsPart（xl/namedSheetViews/namedSheetView1.xml）自動正規化大寫大括號 GUID 並完整讀回篩選條件與通過驗證。</summary>
    [TestMethod]
    public void Given_NamedSheetViewsWithColumnFilters_When_BuiltAndReadBack_Then_EmitsUppercaseGuidsAndRoundTripsWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Views", ws => ws
                .AddHeaderRow("Region", "Owner", "Revenue").AddRow("APAC", "Lin", 500)
                .AddNamedSheetView(v =>
                {
                    v.Name = "APAC Executive View";
                    v.Id = "{a1b2c3d4-e5f6-4789-abcd-0123456789ef}";
                    v.AddFilter("A1:C2", 0, 2);
                }));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        IReadOnlyList<ExcelNamedSheetViewReadInfo> views = read["Views"].NamedSheetViews;
        Assert.AreEqual(1, views.Count);
        Assert.AreEqual("APAC Executive View", views[0].Name);
        Assert.AreEqual("{A1B2C3D4-E5F6-4789-ABCD-0123456789EF}", views[0].Id);
        Assert.AreEqual("A1:C2", views[0].Filters[0].Ref);
        Assert.AreEqual(2, views[0].Filters[0].ColumnFilters.Count);
    }

    /// <summary>測試 SpreadsheetPrinterSettingsPart 二進位檔連結 pageSetup/@r:id 與完整 pageSetup 擴充屬性之寫入、讀回與驗證。</summary>
    [TestMethod]
    public void Given_PrinterSettingsBinaryAndExtendedPageSetup_When_BuiltAndReadBack_Then_RoundTripsBytesAndAllAttributesWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Print", ws => ws
                .AddHeaderRow("ColA", "ColB").AddRow(1, 2)
                .PageSetup(ps => ps.Landscape().A4().Scale(85).PageOrder(ExcelPageOrder.OverThenDown)
                    .BlackAndWhite().Draft().CellComments(ExcelPrintCellComments.AtEnd)
                    .PrintErrors(ExcelPrintErrors.Dash).Copies(3).FirstPageNumber(2).Dpi(300, 300)
                    .PrinterSettings(SamplePrinterDevMode)));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        WorksheetReadData sheet = read["Print"];
        CollectionAssert.AreEqual(SamplePrinterDevMode, sheet.PrinterSettingsBytes);
        Assert.IsNotNull(sheet.PageSetup);
        Assert.AreEqual(85, sheet.PageSetup!.Scale);
        Assert.AreEqual("overThenDown", sheet.PageSetup.PageOrder);
        Assert.IsTrue(sheet.PageSetup.BlackAndWhite);
        Assert.IsTrue(sheet.PageSetup.Draft);
        Assert.AreEqual("atEnd", sheet.PageSetup.CellComments);
        Assert.AreEqual("dash", sheet.PageSetup.PrintErrors);
        Assert.AreEqual(3, sheet.PageSetup.Copies);
        Assert.AreEqual(2, sheet.PageSetup.FirstPageNumber);
        CollectionAssert.AreEqual(SamplePrinterDevMode, sheet.PageSetup.PrinterSettingsBytes);
    }

    /// <summary>測試活頁簿縮圖組件（docProps/thumbnail.png）透過 OoxmlThumbnailCodec 寫入與讀回位元組完全一致且通過驗證。</summary>
    [TestMethod]
    public void Given_WorkbookThumbnailPng_When_BuiltAndReadBack_Then_PreservesExactThumbnailBytesWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .WithThumbnail(MinimalPng)
            .AddSheet("Cover", ws => ws.AddHeaderRow("Title").AddRow("Annual Report"));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        CollectionAssert.AreEqual(MinimalPng, read.ThumbnailBytes);
    }

    #endregion

    #region PivotCharts, ChartStyle/ColorStyle/UserShapes, & 3D/Surface/OfPie Charts

    /// <summary>測試 PivotChart（c:pivotSource）搭配 ChartStylePart、ChartColorStylePart 與 ChartDrawingPart（cdr:userShapes）時，應完整往返讀取並通過驗證。</summary>
    [TestMethod]
    public void Given_PivotChartWithStylePartsAndUserShapes_When_BuiltAndReadBack_Then_RoundTripsPivotSourceAndShapesWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Source", ws => ws.AddHeaderRow(PivotHeaders).AddRow("North", "Hardware", 1200).AddRow("South", "Software", 1850))
            .AddSheet("Dashboard", ws => ws
                .AddPivotTable(pt => pt.Name("SalesPivot").SourceSheet("Source", "A1:C3").TargetCell("A1").AddRowField("Region").AddValueField("Sales", PivotAggregation.Sum, "Total Sales"))
                .AddPivotChart(
                    "SalesPivot",
                    chart => chart.Title("Sales by Region").Type(ChartType.Column).Categories("North", "South")
                        .AddSeries("Total Sales", [1200.0, 1850.0]).WithDefaultStyleParts()
                        .AddUserShape(new ChartUserShapeModel { FromX = 0.08, FromY = 0.08, ToX = 0.45, ToY = 0.25, Text = "Peak Q4", FillHex = "E8F4FD", StrokeHex = "1F4E79" }),
                    fromCell: "E2", toCell: "M16", formatId: 2));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        HashSet<string> entries = ListZipEntries(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        Assert.IsTrue(entries.Contains("xl/charts/style1.xml"));
        Assert.IsTrue(entries.Contains("xl/charts/colors1.xml"));
        Assert.IsTrue(entries.Contains("xl/drawings/chartDrawing1.xml"));
        WorksheetReadData dash = read["Dashboard"];
        Assert.AreEqual(1, dash.Charts.Count);
        Assert.AreEqual("SalesPivot", dash.Charts[0].PivotSourceName);
        Assert.AreEqual(2u, dash.Charts[0].PivotSourceFormatId);
        Assert.AreEqual(1, dash.ChartUserShapes.Count);
        Assert.AreEqual("Peak Q4", dash.ChartUserShapes[0].Text);
        Assert.AreEqual("E8F4FD", dash.ChartUserShapes[0].FillHex);
    }

    /// <summary>測試工作表支援全部 9 種 OOXML 3D、曲面（Surface/Surface3D）與母子圖（PieOfPie/BarOfPie）圖表寫入、讀回與雙版本驗證。</summary>
    [TestMethod]
    public void Given_AllNineThreeDSurfaceAndOfPieCharts_When_BuiltAndReadBack_Then_RoundTripsAllChartTypesWithZeroSdkErrors()
    {
        // Arrange
        ChartType[] threeDTypes = [ChartType.Column3D, ChartType.Bar3D, ChartType.Line3D, ChartType.Pie3D, ChartType.Area3D];
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Charts3D", ws =>
            {
                ws.AddHeaderRow("Period", "A", "B").AddRow("Q1", 120, 80);
                int row = 2;
                for (int i = 0; i < threeDTypes.Length; i++)
                {
                    ChartType ct = threeDTypes[i];
                    ws.AddChart(c => c.Type(ct).Title(ct.ToString()).Categories(ChartCategories).AddSeries("A", ChartSeriesA).With3DView(20, 30, 35, true), $"D{row}", $"K{row + 10}");
                    row += 12;
                }

                ws.AddChart(c => c.Type(ChartType.Surface).Title("Surface").Categories(ChartCategories).AddSeries("Row1", ChartSeriesA).AddSeries("Row2", ChartSeriesB).With3DView(25, 40, 30, true), "M2", "T12");
                ws.AddChart(c => c.Type(ChartType.Surface3D).Title("Surface3D").Categories(ChartCategories).AddSeries("Row1", ChartSeriesA).AddSeries("Row2", ChartSeriesB).With3DView(18, 28, 30, true), "M14", "T24");
                ws.AddChart(c => c.Type(ChartType.PieOfPie).Title("PieOfPie").Categories(OfPieCategories).AddSeries("Share", OfPieValues).WithOfPieSplitPosition(2.0), "M26", "T36");
                ws.AddChart(c => c.Type(ChartType.BarOfPie).Title("BarOfPie").Categories(OfPieCategories).AddSeries("Share", OfPieValues).WithOfPieSplitPosition(2.0), "M38", "T48");
            });

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        IReadOnlyList<OoxmlChartReadData> charts = read["Charts3D"].Charts;
        Assert.AreEqual(9, charts.Count);
        Assert.AreEqual(ChartType.Column3D, charts[0].ChartType);
        Assert.AreEqual(20, charts[0].View3D?.RotX);
        Assert.AreEqual(ChartType.Bar3D, charts[1].ChartType);
        Assert.AreEqual(ChartType.Line3D, charts[2].ChartType);
        Assert.AreEqual(ChartType.Pie3D, charts[3].ChartType);
        Assert.AreEqual(ChartType.Area3D, charts[4].ChartType);
        Assert.AreEqual(ChartType.Surface, charts[5].ChartType);
        Assert.AreEqual(ChartType.Surface3D, charts[6].ChartType);
        Assert.AreEqual(ChartType.PieOfPie, charts[7].ChartType);
        Assert.AreEqual(2.0, charts[7].OfPieSplitPosition);
        Assert.AreEqual(ChartType.BarOfPie, charts[8].ChartType);
    }

    #endregion

    #region Excel SmartArt (5x dgm:* Parts) & Template Editing

    /// <summary>測試於工作表新增 SmartArt 圖表時，應產生 5 個 dgm/dsp 組件、於 WorkbookReader 透過 SmartArtXmlCodec 完整讀回並通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_WorksheetSmartArtDiagram_When_BuiltAndReadBack_Then_EmitsFivePartsAndRoundTripsNodesWithZeroSdkErrors()
    {
        // Arrange
        var diagram = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess, AccentColorHex = "#1F4E79" };
        diagram.Nodes.Add(new SmartArtNode("n1", "Ingest"));
        diagram.Nodes.Add(new SmartArtNode("n2", "Transform"));
        diagram.Nodes.Add(new SmartArtNode("n3", "Publish"));
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Flow", ws => ws.AddHeaderRow("Pipeline").AddSmartArt(diagram, "B2", "J14", "ETL Flow"));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        HashSet<string> entries = ListZipEntries(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        Assert.IsTrue(entries.Contains("xl/diagrams/data1.xml"));
        Assert.IsTrue(entries.Contains("xl/diagrams/layout1.xml"));
        Assert.IsTrue(entries.Contains("xl/diagrams/colors1.xml"));
        Assert.IsTrue(entries.Contains("xl/diagrams/quickStyle1.xml"));
        Assert.IsTrue(entries.Contains("xl/diagrams/drawing1.xml"));
        WorksheetReadData sheet = read["Flow"];
        Assert.AreEqual(1, sheet.SmartArtDiagrams.Count);
        Assert.AreEqual("ETL Flow", sheet.SmartArtDiagrams[0].Name);
        Assert.AreEqual(SmartArtLayoutKind.BasicProcess, sheet.SmartArtDiagrams[0].Diagram.Layout);
        Assert.AreEqual("Transform", sheet.SmartArtDiagrams[0].Diagram.Nodes[1].Text);
        Assert.IsTrue(sheet.Drawings.Any(d => d.Kind == SpreadsheetDrawingItemKind.SmartArt));
    }

    /// <summary>測試 WorkbookTemplateEditor.UpdateSmartArtNodeText 同步更新 dgm:dataModel 與 dsp:drawing 節點文字並通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_WorkbookWithSmartArt_When_UpdateSmartArtNodeTextInTemplateEditor_Then_UpdatesNodeTextWithZeroSdkErrors()
    {
        // Arrange
        var diagram = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicCycle, AccentColorHex = "0F6CBD" };
        diagram.Nodes.Add(new SmartArtNode("s1", "Plan"));
        diagram.Nodes.Add(new SmartArtNode("s2", "Build"));
        diagram.Nodes.Add(new SmartArtNode("s3", "Verify"));
        byte[] initial = MorionDocument.CreateWorkbook().AddSheet("Cycle", ws => ws.AddSmartArt(diagram, "B2", "I12", "Release Cycle")).ToBytes();

        // Act
        byte[] edited = WorkbookTemplateEditor.Open(initial)
            .UpdateSmartArtNodeText("Cycle", diagramIndex: 0, nodeIndex: 1, newText: "Build & Ship")
            .ToBytes();
        WorkbookReadData read = WorkbookReader.Read(edited);

        // Assert
        AssertZeroSdkErrors(edited);
        Assert.AreEqual("Build & Ship", read["Cycle"].SmartArtDiagrams[0].Diagram.Nodes[1].Text);
        Assert.IsTrue(read["Cycle"].SmartArtDiagrams[0].Diagram.FallbackShapeCount > 0);
    }

    /// <summary>測試 WorkbookTemplateEditor.AddSmartArt 可於既有活頁簿插入合法 5 組件 SmartArt 並通過驗證。</summary>
    [TestMethod]
    public void Given_ExistingWorkbook_When_AddSmartArtInTemplateEditor_Then_AddsValidDiagramWithZeroSdkErrors()
    {
        // Arrange
        byte[] initial = MorionDocument.CreateWorkbook().AddSheet("Org", ws => ws.AddHeaderRow("Department").AddRow("Engineering")).ToBytes();
        var model = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.Hierarchy, AccentColorHex = "2B579A" };
        model.Nodes.Add(new SmartArtNode("ceo", "CEO", [new SmartArtNode("cto", "CTO"), new SmartArtNode("cfo", "CFO")]));

        // Act
        byte[] edited = WorkbookTemplateEditor.Open(initial).AddSmartArt("Org", model, "C2", "K16", "OrgChart").ToBytes();
        WorkbookReadData read = WorkbookReader.Read(edited);

        // Assert
        AssertZeroSdkErrors(edited);
        Assert.AreEqual(1, read["Org"].SmartArtDiagrams.Count);
        Assert.AreEqual(SmartArtLayoutKind.Hierarchy, read["Org"].SmartArtDiagrams[0].Diagram.Layout);
        Assert.AreEqual(2, read["Org"].SmartArtDiagrams[0].Diagram.Nodes[0].Children!.Count);
    }

    /// <summary>測試 UpdateSmartArtNodeText 指定超出範圍的節點索引時，應拋出 ArgumentOutOfRangeException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_OutOfRangeSmartArtNodeIndex_When_UpdateSmartArtNodeText_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var diagram = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicBlockList };
        diagram.Nodes.Add(new SmartArtNode("b1", "OnlyNode"));
        byte[] initial = MorionDocument.CreateWorkbook().AddSheet("Blocks", ws => ws.AddSmartArt(diagram)).ToBytes();
        WorkbookTemplateEditor editor = WorkbookTemplateEditor.Open(initial);

        // Act
        Action act = () => editor.UpdateSmartArtNodeText("Blocks", diagramIndex: 0, nodeIndex: 5, newText: "Invalid");

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region Core x:* Completeness (Workbook, Styles, Worksheet)

    /// <summary>測試活頁簿核心 x:* 元素（calcPr、workbookPr、workbookView、named cellStyles 與 custom tableStyles）完整往返讀取且通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_WorkbookCorePropertiesAndNamedAndTableStyles_When_BuiltAndReadBack_Then_RoundTripsAllMetadataWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .WithCalcProperties(cp => { cp.CalcId = 191029; cp.CalcMode = ExcelCalculationMode.Manual; cp.FullCalcOnLoad = false; cp.Iterate = true; cp.IterateCount = 250; cp.IterateDelta = 0.0001; cp.FullPrecision = true; })
            .WithWorkbookProperties(wp => { wp.Date1904 = true; wp.DefaultThemeVersion = 166925; wp.FilterPrivacy = true; })
            .WithWorkbookView(wv => { wv.ActiveTab = 1; wv.FirstSheet = 0; wv.WindowWidth = 24000; wv.WindowHeight = 14400; wv.XWindow = 120; wv.YWindow = 240; })
            .AddCellStyle("AccentBanner", st => { st.Bold = true; st.FontSizePt = 14.0; st.FontColorHex = "FFFFFF"; st.FillColorHex = "1F4E79"; })
            .AddTableStyle("MorionCorporate", ts =>
            {
                ts.AddElement(ExcelTableStyleElementType.HeaderRow, fillColorHex: "1F4E79", fontColorHex: "FFFFFF", bold: true);
                ts.AddElement(ExcelTableStyleElementType.FirstRowStripe, fillColorHex: "EEF4FA", size: 1);
            })
            .AddSheet("Summary", ws => ws.Cell("A1", c => c.Text("Header").NamedStyle("AccentBanner")))
            .AddSheet("Detail", ws => ws.AddHeaderRow("Key", "Val").AddRow("K1", 10));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        Assert.IsTrue(read.IsDate1904);
        Assert.AreEqual(ExcelCalculationMode.Manual, read.CalcProperties!.CalcMode);
        Assert.IsTrue(read.CalcProperties.Iterate);
        Assert.AreEqual(250, read.CalcProperties.IterateCount);
        Assert.AreEqual(0.0001, read.CalcProperties.IterateDelta!.Value, 1e-9);
        Assert.AreEqual(166925u, read.WorkbookProperties!.DefaultThemeVersion);
        Assert.IsTrue(read.WorkbookProperties.FilterPrivacy);
        Assert.AreEqual(1, read.WorkbookView!.ActiveTab);
        Assert.AreEqual(24000, read.WorkbookView.WindowWidth);
        Assert.AreEqual(120, read.WorkbookView.XWindow);
        Assert.IsTrue(read.NamedCellStyles.Any(s => s.Name == "AccentBanner"));
        Assert.AreEqual(1, read.CustomTableStyles.Count);
        Assert.AreEqual("MorionCorporate", read.CustomTableStyles[0].Name);
        Assert.AreEqual(2, read.CustomTableStyles[0].Elements.Count);
    }

    /// <summary>測試顯式啟用舊版 smartTagPr 與 smartTagTypes 時，應寫入 xl/workbook.xml、通過封裝驗證並由 WorkbookReader 讀回。</summary>
    [TestMethod]
    public void Given_ExplicitLegacySmartTagPropertiesAndTypes_When_BuiltAndReadBack_Then_RoundTripsSmartTagMetadata()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .WithSmartTagProperties(st => { st.Embed = true; st.Show = "all"; })
            .AddSmartTagType("urn:schemas-microsoft-com:office:smarttags", "stockticker", "https://example.invalid/st")
            .AddSheet("Tags", ws => ws.AddHeaderRow("Symbol").AddRow("MRN"));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);
        using var ms = new MemoryStream(bytes, writable: false);
        OoxmlValidationReport pkgValidation = OoxmlPackageValidator.Validate(ms, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsTrue(pkgValidation.IsValid, string.Join("; ", pkgValidation.Issues.Select(i => i.Message)));
        Assert.IsNotNull(read.SmartTags);
        Assert.IsTrue(read.SmartTags!.Embed);
        Assert.AreEqual("all", read.SmartTags.Show);
        Assert.AreEqual("stockticker", read.SmartTags.Types[0].Name);
    }

    /// <summary>測試漸層填滿（Linear/Path）、圖樣填滿、全部 13 種框線樣式與對角線框線、上下標、字型主題與閱讀方向之寫入、讀回與驗證。</summary>
    [TestMethod]
    public void Given_GradientPatternAllThirteenBordersDiagonalVertAlignSchemeReadingOrder_When_BuiltAndReadBack_Then_RoundTripsStylesWithZeroSdkErrors()
    {
        // Arrange
        ExcelBorderStyle[] allThirteenBorders =
        [
            ExcelBorderStyle.Thin, ExcelBorderStyle.Medium, ExcelBorderStyle.Thick, ExcelBorderStyle.Dashed,
            ExcelBorderStyle.Dotted, ExcelBorderStyle.Double, ExcelBorderStyle.Hair, ExcelBorderStyle.MediumDashed,
            ExcelBorderStyle.DashDot, ExcelBorderStyle.MediumDashDot, ExcelBorderStyle.DashDotDot,
            ExcelBorderStyle.MediumDashDotDot, ExcelBorderStyle.SlantDashDot
        ];
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("Styles", ws =>
            {
                ws.Cell("A1", c => c.Text("LinearGrad").GradientFill(ExcelGradientFillOptions.Linear("1F4E79", "D9E1F2", 45.0)));
                ws.Cell("A2", c => c.Text("PathGrad").GradientFill(ExcelGradientFillOptions.Path("FFF2CC", "ED7D31")));
                ws.Cell("A3", c => c.Text("Pattern").PatternFill(ExcelPatternFillType.DarkTrellis, "2E75B6", "F2F2F2"));
                ws.Cell("A4", c => c.Text("Super").Superscript().FontScheme(ExcelFontScheme.Major).ReadingOrder(ExcelReadingOrder.RightToLeft));
                ws.Cell("A5", c => c.Text("Sub").Subscript().FontScheme(ExcelFontScheme.Minor).DiagonalBorder(ExcelBorderStyle.MediumDashed, "C00000", diagonalUp: true, diagonalDown: true));
                for (int i = 0; i < allThirteenBorders.Length; i++)
                {
                    ExcelBorderStyle borderStyle = allThirteenBorders[i];
                    ws.Cell($"B{i + 1}", c => c.Text(borderStyle.ToString()).Border(borderStyle, "333333"));
                }
            });

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        WorksheetReadData sheet = read["Styles"];
        ExcelGradientFillReadInfo? linGrad = sheet.GetCell("A1")!.Style?.Fill?.Gradient;
        Assert.IsNotNull(linGrad);
        Assert.AreEqual("linear", linGrad!.Type);
        Assert.AreEqual(45.0, linGrad.Degree);
        Assert.AreEqual(2, linGrad.Stops.Count);
        Assert.AreEqual("path", sheet.GetCell("A2")!.Style?.Fill?.Gradient?.Type);
        Assert.AreEqual("darkTrellis", sheet.GetCell("A3")!.Style?.Fill?.PatternType);
        Assert.AreEqual("superscript", sheet.GetCell("A4")!.Style?.Font?.VerticalAlign);
        Assert.AreEqual("major", sheet.GetCell("A4")!.Style?.Font?.Scheme);
        Assert.AreEqual(2, sheet.GetCell("A4")!.Style?.Alignment?.ReadingOrder);
        Assert.AreEqual("subscript", sheet.GetCell("A5")!.Style?.Font?.VerticalAlign);
        Assert.AreEqual("minor", sheet.GetCell("A5")!.Style?.Font?.Scheme);
        Assert.IsTrue(sheet.GetCell("A5")!.Style?.Border?.DiagonalUp == true);
        Assert.IsTrue(sheet.GetCell("A5")!.Style?.Border?.DiagonalDown == true);
        Assert.AreEqual("mediumDashed", sheet.GetCell("A5")!.Style?.Border?.Diagonal?.Style);
        Assert.AreEqual("slantDashDot", sheet.GetCell("B13")!.Style?.Border?.Top?.Style);
    }

    /// <summary>測試所有工作表層級核心 x:* 元素（sheetFormatPr、sheetCalcPr、ignoredErrors、scenarios、customSheetViews、dataConsolidate、phoneticPr、cellWatches、oleObjects、sheetPr 與背景圖）之往返讀取與驗證。</summary>
    [TestMethod]
    public void Given_AllWorksheetCoreElementsAndOleObject_When_BuiltAndReadBack_Then_RoundTripsEveryElementWithZeroSdkErrors()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook()
            .AddSheet("CoreSheet", ws => ws
                .WithTabColor("1F4E79")
                .OutlineOptions(summaryBelow: false, summaryRight: false)
                .WithBackgroundImage(MinimalPng)
                .WithSheetFormatProperties(sfp => { sfp.DefaultRowHeight = 22.5; sfp.DefaultColWidth = 14.0; sfp.CustomHeight = true; sfp.OutlineLevelRow = 2; sfp.OutlineLevelCol = 1; })
                .WithSheetCalcProperties(fullCalcOnLoad: true)
                .AddHeaderRow("Metric", "Value").AddRow("TaxRate", 0.08).AddRow("Code", "0042")
                .AddIgnoredError(ie => { ie.Sqref = "B3"; ie.NumberStoredAsText = true; ie.TwoDigitTextYear = true; })
                .AddScenario(sc => { sc.Name = "BaseCase"; sc.User = "Analyst"; sc.Comment = "Baseline assumptions"; sc.AddInputCell("B2", "0.08"); })
                .SetScenariosDisplay(currentIndex: 0, showIndex: 0, sqref: "B2")
                .AddCustomSheetView(v => { v.Scale = 90; v.ShowGridLines = false; v.View = "pageLayout"; v.TopLeftCell = "A1"; })
                .WithDataConsolidate(dc => { dc.Function = ExcelDataConsolidateFunction.Average; dc.TopLabels = true; dc.LeftLabels = true; dc.AddReference("A1:B3", "CoreSheet"); })
                .WithPhoneticProperties(pp => { pp.FontId = 0; pp.Type = ExcelPhoneticType.Hiragana; pp.Alignment = ExcelPhoneticAlignment.Center; })
                .AddCellWatches("B2", "B3")
                .AddOleObject(ole => { ole.ProgId = "Package"; ole.PayloadBytes = SampleOlePayload; ole.Aspect = ExcelOleObjectAspect.Icon; ole.Update = ExcelOleObjectUpdate.OnCall; ole.AltText = "Attached spec package"; }));

        // Act
        byte[] bytes = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(bytes);

        // Assert
        AssertZeroSdkErrors(bytes);
        WorksheetReadData sheet = read["CoreSheet"];
        Assert.AreEqual("#1F4E79", sheet.TabColorHex);
        Assert.IsFalse(sheet.OutlineSummaryBelow);
        Assert.IsFalse(sheet.OutlineSummaryRight);
        CollectionAssert.AreEqual(MinimalPng, sheet.BackgroundImageBytes);
        Assert.AreEqual(22.5, sheet.SheetFormatProperties!.DefaultRowHeight);
        Assert.AreEqual(14.0, sheet.SheetFormatProperties.DefaultColWidth);
        Assert.IsTrue(sheet.SheetCalcProperties!.FullCalcOnLoad);
        Assert.AreEqual(1, sheet.IgnoredErrors.Count);
        Assert.IsTrue(sheet.IgnoredErrors[0].NumberStoredAsText);
        Assert.AreEqual("BaseCase", sheet.Scenarios!.Scenarios[0].Name);
        Assert.AreEqual("0.08", sheet.Scenarios.Scenarios[0].InputCells[0].Value);
        Assert.AreEqual(90, sheet.CustomSheetViews[0].Scale);
        Assert.AreEqual(ExcelDataConsolidateFunction.Average, sheet.DataConsolidate!.Function);
        Assert.AreEqual(ExcelPhoneticType.Hiragana, sheet.PhoneticProperties!.Type);
        Assert.AreEqual(2, sheet.CellWatches.Count);
        Assert.AreEqual("Package", sheet.OleObjects[0].ProgId);
        Assert.AreEqual("Attached spec package", sheet.OleObjects[0].AltText);
        CollectionAssert.AreEqual(SampleOlePayload, sheet.OleObjects[0].PayloadBytes);
    }

    #endregion

    #region Template Editor Mutations, Round-Trip Preservation, Merger & Negative Boundaries

    /// <summary>測試 WorkbookTemplateEditor 於含動態陣列活頁簿上執行 SetRichValue、AddIgnoredError、AddScenario 與 SetThumbnail 時，保留既有 XLDAPR 且通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_DynamicArrayWorkbook_When_MutatedWithCompanionPartsTemplateEditorApis_Then_PreservesDynamicArrayAndValidatesCleanly()
    {
        // Arrange
        byte[] initial = MorionDocument.CreateWorkbook()
            .AddSheet("Model", ws => ws.AddHeaderRow("Item", "Spill").Cell("A2", c => c.Text("Widget")).Cell("B2", c => c.Formula("SEQUENCE(2)").DynamicArray()))
            .ToBytes();

        // Act
        byte[] edited = WorkbookTemplateEditor.Open(initial)
            .SetRichValue("Model", "A2", "_product", [("SKU", ExcelRichValueKeyType.String, "W-100"), ("Qty", ExcelRichValueKeyType.Int32, "5")], "Widget")
            .AddIgnoredError("Model", ie => { ie.Sqref = "A2"; ie.NumberStoredAsText = true; })
            .AddScenario("Model", sc => { sc.Name = "Upside"; sc.AddInputCell("A2", "Temp"); })
            .RemoveScenario("Model", "Upside")
            .AddScenario("Model", sc => { sc.Name = "Growth"; sc.AddInputCell("A2", "WidgetPro"); })
            .SetThumbnail(MinimalPng)
            .ToBytes();
        WorkbookReadData read = WorkbookReader.Read(edited);

        // Assert
        AssertZeroSdkErrors(edited);
        Assert.IsTrue(read["Model"].GetCell("B2")!.IsDynamicArray);
        Assert.AreEqual(0, read["Model"].GetCell("A2")!.RichValueIndex);
        Assert.AreEqual("W-100", read.RichData!.Records[0].FieldsByName["SKU"]);
        Assert.AreEqual(1, read["Model"].IgnoredErrors.Count);
        Assert.AreEqual("Growth", read["Model"].Scenarios!.Scenarios[0].Name);
        CollectionAssert.AreEqual(MinimalPng, read.ThumbnailBytes);
    }

    /// <summary>測試使用 WorkbookTemplateEditor 僅修改一般儲存格時，完整無損保留所有 OOXML 離線組件並通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_CompanionPartsWorkbookWithAllParts_When_EditingUnrelatedCellInTemplateEditor_Then_PreservesAllCompanionPartsPartsWithZeroSdkErrors()
    {
        // Arrange
        var dgm = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicRelationship };
        dgm.Nodes.Add(new SmartArtNode("r1", "Input"));
        dgm.Nodes.Add(new SmartArtNode("r2", "Output"));
        byte[] initial = MorionDocument.CreateWorkbook()
            .WithThumbnail(MinimalPng)
            .WithRichData(rd => rd.AddKeyValueRecord("_tag", [("Code", ExcelRichValueKeyType.String, "OK")], "OK"))
            .AddSheet("KeepAll", ws => ws
                .AddHeaderRow("Status", "Notes").Cell("A2", c => c.Text("OK").WithRichValue(1)).Cell("B2", c => c.Text("Original"))
                .WithSortMap(sm => { sm.RowRef = "A2:B2"; sm.AddRowMapping(2, 2); })
                .AddNamedSheetView(v => { v.Name = "SavedView"; v.AddFilter("A1:B2", 0); })
                .WithPrinterSettings(SamplePrinterDevMode)
                .AddSmartArt(dgm, "D2", "J10", "RelDiagram"))
            .ToBytes();

        // Act
        byte[] roundTripped = WorkbookTemplateEditor.Open(initial).SetCellValue("KeepAll", "B2", "Updated").ToBytes();
        WorkbookReadData read = WorkbookReader.Read(roundTripped);

        // Assert
        AssertZeroSdkErrors(roundTripped);
        Assert.AreEqual("Updated", read["KeepAll"].GetCell("B2")!.AsString());
        Assert.AreEqual("OK", read.RichData!.Records[0].FieldsByName["Code"]);
        Assert.IsNotNull(read["KeepAll"].SortMap);
        Assert.AreEqual("SavedView", read["KeepAll"].NamedSheetViews[0].Name);
        CollectionAssert.AreEqual(SamplePrinterDevMode, read["KeepAll"].PrinterSettingsBytes);
        Assert.AreEqual(1, read["KeepAll"].SmartArtDiagrams.Count);
        CollectionAssert.AreEqual(MinimalPng, read.ThumbnailBytes);
    }

    /// <summary>測試 WorkbookMerger 合併含 SmartArt、OLE 物件、列印設定與 NamedSheetViews 之兩份活頁簿時，應正確重映射關聯並通過雙版本驗證。</summary>
    [TestMethod]
    public void Given_TwoCompanionPartsWorkbooksWithSmartArtOleAndNamedViews_When_Merged_Then_PreservesAllDependenciesWithZeroSdkErrors()
    {
        // Arrange
        byte[] first = MorionDocument.CreateWorkbook().AddSheet("Base", ws => ws.AddHeaderRow("A").AddRow(1)).ToBytes();
        var diagram = new SmartArtDiagramModel { Layout = SmartArtLayoutKind.BasicProcess };
        diagram.Nodes.Add(new SmartArtNode("m1", "MergeStep1"));
        diagram.Nodes.Add(new SmartArtNode("m2", "MergeStep2"));
        byte[] second = MorionDocument.CreateWorkbook()
            .AddSheet("Annex", ws => ws
                .AddHeaderRow("Item").AddRow("Value")
                .WithPrinterSettings(SamplePrinterDevMode)
                .AddNamedSheetView(v => { v.Name = "AnnexView"; v.AddFilter("A1:A2", 0); })
                .AddOleObject(o => { o.ProgId = "Package"; o.PayloadBytes = SampleOlePayload; })
                .AddSmartArt(diagram, "C2", "I10", "MergedSmartArt"))
            .ToBytes();

        // Act
        byte[] merged = WorkbookMerger.Merge([first, second]);
        WorkbookReadData read = WorkbookReader.Read(merged);

        // Assert
        AssertZeroSdkErrors(merged);
        Assert.AreEqual(2, read.Sheets.Count);
        Assert.AreEqual("MergeStep2", read["Annex"].SmartArtDiagrams[0].Diagram.Nodes[1].Text);
        Assert.AreEqual(1, read["Annex"].OleObjects.Count);
        CollectionAssert.AreEqual(SamplePrinterDevMode, read["Annex"].PrinterSettingsBytes);
        Assert.AreEqual(1, read["Annex"].NamedSheetViews.Count);
    }

    /// <summary>測試 AddOleObject 傳入空二進位資料時，應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_EmptyOlePayload_When_AddOleObject_Then_ThrowsArgumentException()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook();

        // Act
        Action act = () => wb.AddSheet("InvalidOle", ws => ws.AddOleObject(o => { o.ProgId = "Package"; o.PayloadBytes = Array.Empty<byte>(); }));

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試 GradientFill 僅指定單一色標時，應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_GradientWithSingleStop_When_GradientFill_Then_ThrowsArgumentException()
    {
        // Arrange
        var invalidGradient = new ExcelGradientFillOptions();
        invalidGradient.AddStop(0.0, "1F4E79");
        WorkbookBuilder wb = MorionDocument.CreateWorkbook();

        // Act
        Action act = () => wb.AddSheet("BadGrad", ws => ws.Cell("A1", c => c.GradientFill(invalidGradient)));

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試 WorkbookTemplateEditor.SetThumbnail 傳入空位元組陣列時，應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_EmptyThumbnailBytes_When_SetThumbnailInTemplateEditor_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] initial = MorionDocument.CreateWorkbook().AddSheet("S1", ws => ws.AddRow(1)).ToBytes();
        WorkbookTemplateEditor editor = WorkbookTemplateEditor.Open(initial);

        // Act
        Action act = () => editor.SetThumbnail(Array.Empty<byte>());

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試 AddScenario 未提供任何輸入儲存格時，應拋出 ArgumentException（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_ScenarioWithoutInputCells_When_AddScenario_Then_ThrowsArgumentException()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook();

        // Act
        Action act = () => wb.AddSheet("BadScenario", ws => ws.AddScenario(sc => sc.Name = "EmptyScenario"));

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試含有巨集副檔名 .xlsm 的路徑傳入 WorkbookReader.Read 時，應維持嚴格拒絕並拋出 NotSupportedException。</summary>
    [TestMethod]
    public void Given_MacroEnabledXlsmPath_When_WorkbookReaderReads_Then_ThrowsNotSupportedException()
    {
        // Arrange
        const string macroPath = "report_with_macros.xlsm";

        // Act
        Action act = () => WorkbookReader.Read(macroPath);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    #endregion

    private static void AssertZeroSdkErrors(byte[] packageBytes)
    {
        List<string> office2021Errors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(packageBytes, OoxmlDocumentKind.Spreadsheet);
        List<string> m365Errors = ValidateMicrosoft365(packageBytes);
        Assert.AreEqual(0, office2021Errors.Count, string.Join(Environment.NewLine, office2021Errors));
        Assert.AreEqual(0, m365Errors.Count, string.Join(Environment.NewLine, m365Errors));
    }

    private static HashSet<string> ListZipEntries(byte[] packageBytes)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(packageBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read, leaveOpen: false);
        foreach (ZipArchiveEntry entry in archive.Entries)
            set.Add(entry.FullName.Replace('\\', '/'));
        return set;
    }

    private static List<string> ValidateMicrosoft365(byte[] packageBytes)
    {
        using var ms = new MemoryStream(packageBytes);
        using SpreadsheetDocument doc = SpreadsheetDocument.Open(ms, false);
        var validator = new OpenXmlValidator(FileFormatVersions.Microsoft365);
        var errors = new List<string>();
        foreach (ValidationErrorInfo err in validator.Validate(doc))
            errors.Add($"{err.Part?.Uri}: {err.ErrorType} - {err.Description} (Path: {err.Path?.XPath})");
        return errors;
    }
}
