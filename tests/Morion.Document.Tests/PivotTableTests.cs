using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PivotTableTests
{
    private static readonly string[] SalesHeaders = { "Region", "Category", "Year", "Sales", "Units" };
    private static readonly string[] ExpectedRegionItems = { "North", "South", "East" };
    private static readonly string[] ExpectedColFieldXs = { "1", "-2" };

    private static readonly object?[][] SalesRows =
    {
        new object?[] { "North", "Software", 2025, 12500.5, 10 },
        new object?[] { "South", "Hardware", 2025, 8400.0, 4 },
        new object?[] { "North", "Hardware", 2026, 9200.25, 5 },
        new object?[] { "East", "Software", 2026, 15000.0, 12 }
    };

    /// <summary>
    /// 測試建立完整原生樞紐分析表（含列、欄、篩選、多數值欄位、自訂名稱、數字格式與樣式）應通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_MultiAxisPivotTableWithMultipleValues_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("SalesData", ws => ws.AddTable(SalesHeaders, SalesRows))
            .AddSheet("PivotSummary", ws => ws
                .AddPivotTable(pt => pt
                    .Name("SalesPivot")
                    .SourceSheet("SalesData", "A1:E5")
                    .TargetCell("A3")
                    .AddRowField("Region")
                    .AddColumnField("Category")
                    .AddFilterField("Year")
                    .AddValueField("Sales", PivotAggregation.Sum, "Total Sales", "#,##0.00")
                    .AddValueField("Units", PivotAggregation.Average, "Avg Units", "0.0")
                    .Style("PivotStyleMedium9")
                    .ShowRowGrandTotals(true)
                    .ShowColumnGrandTotals(true)));

        // Act
        byte[] bytes = wb.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        OoxmlValidationReport report = MorionDocument.Validate(new MemoryStream(bytes), OoxmlDocumentKind.Spreadsheet);
        OoxmlInspectionReport inspect = MorionDocument.Inspect(new MemoryStream(bytes));

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(report.IsValid, string.Join(Environment.NewLine, report.Issues));
        Assert.AreEqual("1", inspect.Statistics["PivotTables"]);
    }

    /// <summary>
    /// 測試樞紐分析表快取定義與快取紀錄應填入真實來源資料列、sharedItems 唯一字串項目與純數值欄位 min/max 屬性。
    /// </summary>
    [TestMethod]
    public void Given_PivotTableSourceData_When_InspectingCacheXml_Then_PopulatesRealRecordsAndSharedItems()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("SalesData", ws => ws.AddTable(SalesHeaders, SalesRows))
            .AddSheet("PivotSummary", ws => ws
                .AddPivotTable(pt => pt
                    .Name("SalesPivot")
                    .SourceSheet("SalesData", "A1:E5")
                    .TargetCell("B4")
                    .AddRowField("Region")
                    .AddColumnField("Category")
                    .AddValueField("Sales", PivotAggregation.Sum)
                    .AddValueField("Units", PivotAggregation.Count)));

        // Act
        byte[] bytes = wb.ToBytes();
        XDocument cacheDef = ReadZipXml(bytes, "xl/pivotCache/pivotCacheDefinition1.xml");
        XDocument cacheRec = ReadZipXml(bytes, "xl/pivotCache/pivotCacheRecords1.xml");
        XDocument pivotXml = ReadZipXml(bytes, "xl/pivotTables/pivotTable1.xml");
        XDocument workbookXml = ReadZipXml(bytes, "xl/workbook.xml");

        // Assert
        Assert.AreEqual("1", (string?)cacheDef.Root?.Attribute("refreshOnLoad"));
        Assert.AreEqual("4", (string?)cacheDef.Root?.Attribute("recordCount"));
        List<XElement> cacheFields = cacheDef.Descendants().Where(e => e.Name.LocalName == "cacheField").ToList();
        Assert.AreEqual(5, cacheFields.Count);

        // Region sharedItems: North, South, East
        List<string> regionItems = cacheFields[0].Descendants().Where(e => e.Name.LocalName == "s")
            .Select(e => (string)e.Attribute("v")!).ToList();
        CollectionAssert.AreEqual(ExpectedRegionItems, regionItems);

        // Sales numeric-only field: minValue=8400, maxValue=15000
        XElement salesShared = cacheFields[3].Elements().First(e => e.Name.LocalName == "sharedItems");
        Assert.AreEqual("0", (string?)salesShared.Attribute("containsString"));
        Assert.AreEqual("1", (string?)salesShared.Attribute("containsNumber"));
        Assert.AreEqual("8400", (string?)salesShared.Attribute("minValue"));
        Assert.AreEqual("15000", (string?)salesShared.Attribute("maxValue"));

        // 4 real <r> records
        List<XElement> records = cacheRec.Descendants().Where(e => e.Name.LocalName == "r").ToList();
        Assert.AreEqual(4, records.Count);
        Assert.AreEqual("0", (string?)records[0].Elements().ElementAt(0).Attribute("v")); // North -> idx 0
        Assert.AreEqual("12500.5", (string?)records[0].Elements().ElementAt(3).Attribute("v"));

        // >1 value field emits <field x="-2"/> in <colFields>
        List<string> colFieldXs = pivotXml.Descendants().First(e => e.Name.LocalName == "colFields")
            .Elements().Select(e => (string)e.Attribute("x")!).ToList();
        CollectionAssert.AreEqual(ExpectedColFieldXs, colFieldXs);

        // <pivotCaches> placed after <calcPr> in workbook.xml
        List<string> wbChildNames = workbookXml.Root!.Elements().Select(e => e.Name.LocalName).ToList();
        Assert.IsTrue(wbChildNames.IndexOf("pivotCaches") > wbChildNames.IndexOf("calcPr"));
    }

    /// <summary>
    /// 測試來源資料含布林與空白儲存格時，快取紀錄應正確輸出 b 與 m 元素並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_SourceDataWithBooleansAndBlanks_When_BuildingPivotTable_Then_EmitsBooleanAndMissingRecordsWithZeroSdkErrors()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws => ws
                .AddHeaderRow("Group", "Active", "Amount")
                .AddRow("A", true, 100)
                .AddRow("B", false, null)
                .AddRow("A", true, 250))
            .AddSheet("Summary", ws => ws
                .AddPivotTable(pt => pt
                    .SourceSheet("Data", "A1:C4")
                    .TargetCell("A1")
                    .AddRowField("Group")
                    .AddValueField("Amount", PivotAggregation.Max)));

        // Act
        byte[] bytes = wb.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        XDocument cacheRec = ReadZipXml(bytes, "xl/pivotCache/pivotCacheRecords1.xml");
        List<XElement> rows = cacheRec.Descendants().Where(e => e.Name.LocalName == "r").ToList();

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("b", rows[0].Elements().ElementAt(1).Name.LocalName);
        Assert.AreEqual("1", (string?)rows[0].Elements().ElementAt(1).Attribute("v"));
        Assert.AreEqual("m", rows[1].Elements().ElementAt(2).Name.LocalName);
    }

    /// <summary>
    /// 測試樞紐分析表參照不存在的來源欄位名稱時，ToBytes 應擲出 InvalidOperationException。
    /// </summary>
    [TestMethod]
    public void Given_PivotTableWithUnknownFieldHeader_When_BuildingWorkbook_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("SalesData", ws => ws.AddTable(SalesHeaders, SalesRows))
            .AddSheet("PivotSummary", ws => ws
                .AddPivotTable(pt => pt
                    .SourceSheet("SalesData", "A1:E5")
                    .AddRowField("NonExistentColumn")
                    .AddValueField("Sales")));

        // Act & Assert
        Assert.ThrowsException<InvalidOperationException>(() => wb.ToBytes());
    }

    private static XDocument ReadZipXml(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = zip.GetEntry(entryPath)!;
        using Stream s = entry.Open();
        return OoxmlXmlSecurity.LoadSecureXDocument(s);
    }
}
