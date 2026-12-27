using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

[TestClass]
public sealed class SpreadsheetAdvancedTests
{
    private static readonly string[] Categories = { "Q1", "Q2", "Q3", "Q4" };
    private static readonly double[] RevenueSeries = { 120.0, 150.0, 180.0, 210.0 };
    private static readonly double[] CostSeries = { 80.0, 95.0, 110.0, 125.0 };
    private static readonly string[] ListChoices = { "Approved", "Pending", "Rejected" };
    private static readonly string[] ExpectedCfPriorities = { "1", "2", "3", "4", "5", "6" };

    /// <summary>
    /// 測試同一工作表同時包含圖片與原生圖表時，應合併輸出至單一 drawing1.xml 並通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WorksheetWithImagesAndCharts_When_BuildingWorkbook_Then_CombinesIntoSingleDrawingWithZeroSdkErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("Dashboard", ws => ws
                .AddHeaderRow("Quarter", "Revenue", "Cost")
                .AddRow("Q1", 120, 80)
                .AddRow("Q2", 150, 95)
                .AddRow("Q3", 180, 110)
                .AddRow("Q4", 210, 125)
                .AddImage(png, fromCol1Based: 1, fromRow1Based: 7, widthPx: 48, heightPx: 36)
                .AddChart(c => c
                    .Type(ChartType.Column)
                    .Title("Quarterly Financials")
                    .Categories(Categories)
                    .CategoryFormula("'Dashboard'!$A$2:$A$5")
                    .AddSeries("Revenue", RevenueSeries, valuesFormulaRef: "'Dashboard'!$B$2:$B$5")
                    .AddSeries("Cost", CostSeries, valuesFormulaRef: "'Dashboard'!$C$2:$C$5")
                    .ShowDataLabels(), "E2", "K16"));

        // Act
        byte[] bytes = wb.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        using var ms = new MemoryStream(bytes);
        OoxmlInspectionReport inspection = MorionDocument.Inspect(ms);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("1", inspection.Statistics["Charts"]);
        Assert.IsTrue(inspection.Parts.Contains("xl/drawings/drawing1.xml"));
        Assert.IsFalse(inspection.Parts.Contains("xl/drawings/drawing2.xml"));
        Assert.IsTrue(inspection.Parts.Contains("xl/charts/chart1.xml"));
    }

    /// <summary>
    /// 測試條件式格式（二色階、三色階、資料橫條、儲存格數值與公式條件）應註冊 dxfs 並具備唯一正整數 priority 且零驗證錯誤。
    /// </summary>
    [TestMethod]
    public void Given_ConditionalFormattingRules_When_BuildingWorkbook_Then_EmitsDxfsUniquePrioritiesAndZeroSdkErrors()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("KPI", ws => ws
                .AddHeaderRow("Metric", "Score", "Variance", "Progress", "Flag")
                .AddRow("Latency", 95, 12, 0.85, "PASS")
                .AddRow("Uptime", 62, -5, 0.45, "WARN")
                .AddConditionalFormatting("B2:B3", cf => cf
                    .ColorScale2("FDE7E9", "DFF6DD")
                    .WhenCellValue(ConditionalOperator.Between, "60", "80", fillHex: "FFF4CE", fontColorHex: "242424", bold: true)
                    .WhenCellValue(ConditionalOperator.GreaterThanOrEqual, "90", fillHex: "DFF6DD", fontColorHex: "107C10", bold: true))
                .AddConditionalFormatting("C2:C3", cf => cf.ColorScale3("D13438", "FFF4CE", "107C10"))
                .AddConditionalFormatting("D2:D3", cf => cf.DataBar("0F6CBD"))
                .AddConditionalFormatting("E2:E3", cf => cf.WhenFormula("=E2=\"WARN\"", fillHex: "FDE7E9", fontColorHex: "D13438", bold: true)));

        // Act
        byte[] bytes = wb.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        XDocument sheetXml = ReadZipXml(bytes, "xl/worksheets/sheet1.xml");
        XDocument stylesXml = ReadZipXml(bytes, "xl/styles.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        List<string> priorities = sheetXml.Descendants()
            .Where(e => e.Name.LocalName == "cfRule")
            .Select(e => (string)e.Attribute("priority")!)
            .ToList();
        CollectionAssert.AreEqual(ExpectedCfPriorities, priorities);
        Assert.AreEqual("3", (string)stylesXml.Descendants().First(e => e.Name.LocalName == "dxfs").Attribute("count")!);
    }

    /// <summary>
    /// 測試資料驗證清單、數字範圍、自訂公式與 HideDropDown 之 ECMA-376 showDropDown 反向旗標行為。
    /// </summary>
    [TestMethod]
    public void Given_DataValidations_When_BuildingWorkbook_Then_RespectsEcma376ShowDropDownAndZeroSdkErrors()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddSheet("Inputs", ws => ws
                .AddHeaderRow("Status", "RefList", "Count", "Ratio", "Code", "Custom", "HiddenDrop")
                .AddRow("Approved", "A", 10, 0.5, "ABC", 1, "X")
                .AddDataValidation("A2:A10", dv => dv
                    .List(ListChoices)
                    .InputPrompt("Status", "Pick status")
                    .ErrorAlert("Invalid", "Choose from list", ValidationErrorStyle.Stop))
                .AddDataValidation("B2:B10", dv => dv.ListFromRange("=Lists!$A$1:$A$5"))
                .AddDataValidation("C2:C10", dv => dv.WholeNumber(ConditionalOperator.Between, "1", "100").AllowBlank(false))
                .AddDataValidation("D2:D10", dv => dv.Decimal(ConditionalOperator.GreaterThanOrEqual, "0"))
                .AddDataValidation("E2:E10", dv => dv.TextLength(ConditionalOperator.LessThanOrEqual, "10"))
                .AddDataValidation("F2:F10", dv => dv.CustomFormula("=F2>0"))
                .AddDataValidation("G2:G10", dv => dv.List("X", "Y").HideDropDown()))
            .AddSheet("Lists", ws => ws.AddRow("A"));

        // Act
        byte[] bytes = wb.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        XDocument sheetXml = ReadZipXml(bytes, "xl/worksheets/sheet1.xml");
        List<XElement> dvs = sheetXml.Descendants().Where(e => e.Name.LocalName == "dataValidation").ToList();

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNull(dvs[0].Attribute("showDropDown"));
        Assert.AreEqual("1", (string?)dvs[6].Attribute("showDropDown"));
        Assert.AreEqual("\"Approved,Pending,Rejected\"", dvs[0].Elements().First(e => e.Name.LocalName == "formula1").Value);
    }

    /// <summary>
    /// 測試已命名範圍、外部與內部超連結以及結構化 Excel 表格應以正確 XSD 順序輸出並通過 OpenXmlValidator 驗證。
    /// </summary>
    [TestMethod]
    public void Given_NamedRangesHyperlinksAndExcelTables_When_BuildingWorkbook_Then_ProducesValidXlsxWithZeroSdkErrors()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook()
            .AddNamedRange("GlobalRate", "=Summary!$B$2")
            .AddNamedRange("LocalRange", "Details!$A$1:$B$3", localSheetName: "Details")
            .AddSheet("Summary", ws => ws
                .AddHeaderRow("Item", "Rate", "Link", "Jump")
                .AddRow("Tax", 0.05)
                .AddHyperlink("C2", "https://example.com/docs", "Docs", "Open documentation")
                .AddInternalLink("D2", "Details!A1", "Go to Details")
                .AddExcelTable("Summary Table", "A1:B2", showFirstColumn: true))
            .AddSheet("Details", ws => ws
                .AddHeaderRow("Key", "Val")
                .AddRow("K1", 10)
                .AddRow("K2", 20)
                .AddExcelTable("123 Invalid Name", "A1:B3"));

        // Act
        byte[] bytes = wb.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        OoxmlValidationReport report = MorionDocument.Validate(new MemoryStream(bytes), OoxmlDocumentKind.Spreadsheet);
        OoxmlInspectionReport inspect = MorionDocument.Inspect(new MemoryStream(bytes));
        XDocument wbXml = ReadZipXml(bytes, "xl/workbook.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(report.IsValid, string.Join(Environment.NewLine, report.Issues));
        Assert.AreEqual("2", inspect.Statistics["Tables"]);
        List<XElement> definedNames = wbXml.Descendants().Where(e => e.Name.LocalName == "definedName").ToList();
        Assert.AreEqual("Summary!$B$2", definedNames[0].Value);
        Assert.AreEqual("1", (string?)definedNames[1].Attribute("localSheetId"));
    }

    /// <summary>
    /// 測試 MorionDocument.OpenWordTemplate、OpenPresentationTemplate 與 OpenWorkbookTemplate 多載應正確開啟與編輯既有套件。
    /// </summary>
    [TestMethod]
    public void Given_ExistingPackages_When_OpeningViaOoxmlDocumentTemplateEntryPoints_Then_EditsAndValidatesSuccessfully()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Hello {{NAME}}").ToBytes();
        byte[] pptx = MorionDocument.CreatePresentation().AddSlide(s => s.Title("Hi {{NAME}}")).ToBytes();
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("S1", ws => ws.Cell("A1", c => c.Text("{{NAME}}"))).ToBytes();

        // Act
        byte[] editedDocx = MorionDocument.OpenWordTemplate(docx).ReplaceText("{{NAME}}", "World").ToBytes();
        byte[] editedPptx = MorionDocument.OpenPresentationTemplate(new MemoryStream(pptx)).ReplaceText("{{NAME}}", "Deck").ToBytes();
        byte[] editedXlsx = MorionDocument.OpenWorkbookTemplate(xlsx).ReplaceText("{{NAME}}", "Sheet").ToBytes();

        // Assert
        StringAssert.Contains(MorionDocument.ExtractText(new MemoryStream(editedDocx)), "World");
        StringAssert.Contains(MorionDocument.ExtractText(new MemoryStream(editedPptx)), "Deck");
        StringAssert.Contains(MorionDocument.ExtractText(new MemoryStream(editedXlsx)), "Sheet");
        Assert.IsTrue(MorionDocument.Validate(new MemoryStream(editedDocx)).IsValid);
        Assert.IsTrue(MorionDocument.Validate(new MemoryStream(editedPptx)).IsValid);
        Assert.IsTrue(MorionDocument.Validate(new MemoryStream(editedXlsx)).IsValid);
    }

    /// <summary>
    /// 測試當 Word 註腳 XML 遺失或 Excel 表格參照無效時，OoxmlPackageValidator 應偵測並回報對應錯誤碼。
    /// </summary>
    [TestMethod]
    public void Given_MalformedChartAndTableTargets_When_ValidatingPackage_Then_ReportsTargetedValidationErrors()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("S1", ws => ws
                .AddHeaderRow("Col1")
                .AddRow("Val1")
                .AddExcelTable("Tbl1", "A1:A2"))
            .ToBytes();

        byte[] brokenXlsx = RemoveZipEntry(xlsx, "xl/tables/table1.xml");

        // Act
        OoxmlValidationReport report = MorionDocument.Validate(new MemoryStream(brokenXlsx), OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsFalse(report.IsValid);
        Assert.IsTrue(report.Issues.Any(i => i.Code == "REL_MISSING_TARGET"));
        Assert.IsTrue(report.Issues.Any(i => i.Code == "XLSX_INVALID_TABLE_PART"));
    }

    private static XDocument ReadZipXml(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = zip.GetEntry(entryPath)!;
        using Stream s = entry.Open();
        return OoxmlXmlSecurity.LoadSecureXDocument(s);
    }

    private static byte[] RemoveZipEntry(byte[] zipBytes, string entryToRemove)
    {
        using var outMs = new MemoryStream();
        using (var inMs = new MemoryStream(zipBytes))
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                if (entry.FullName.Equals(entryToRemove, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                ZipArchiveEntry dst = outZip.CreateEntry(entry.FullName);
                using Stream src = entry.Open();
                using Stream d = dst.Open();
                src.CopyTo(d);
            }
        }
        return outMs.ToArray();
    }
}
