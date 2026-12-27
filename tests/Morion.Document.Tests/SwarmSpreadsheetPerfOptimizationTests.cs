using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 針對 Spreadsheet 直接 UTF-8 封裝寫入器、DOP 緊湊儲存格緩衝區與 525 函數引擎快路徑最佳化之單元測試套件。
/// </summary>
[TestClass]
public sealed class SwarmSpreadsheetPerfOptimizationTests
{
    /// <summary>
    /// 測試超過單一緊湊區塊容量（1,024 格）之多型別強型別 <c>AddRow</c>（含 64-bit <c>long</c>、<c>ulong</c>、<c>decimal</c>、日期、布林、XML 特殊跳脫字元與前後空白保留）應輸出無損資料並通過 OpenXmlValidator 零錯誤驗證（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_CompactRowsExceedingChunkBoundaryWithSpecialXmlAndExactNumerics_When_BuildingWorkbook_Then_ValidatesZeroErrorsAndRoundTripsExactValues()
    {
        // Arrange
        const long exactInt64 = 9007199254740993L;
        const ulong exactUInt64 = 18446744073709551615UL;
        const decimal exactDecimal = 987654321098765432.15m;
        DateTime fixedDate = new(2026, 5, 20, 0, 0, 0, DateTimeKind.Utc);
        WorkbookBuilder builder = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("A & B <Report>").Author("Morion \"Team\"").CreatedUtc(fixedDate).ModifiedUtc(fixedDate))
            .AddSheet("Sales & <Metrics>", ws =>
            {
                ws.FreezePanes(1, 1)
                  .AutoFitColumns()
                  .AddHeaderRow("ID", "Label", "BigInt64", "BigUInt64", "ExactDec", "Active", "Updated", "Score");

                ws.AddRow(1, "  Leading & <Trailing> \"Quote\"  ", exactInt64, exactUInt64, exactDecimal, true, fixedDate, 99.75);
                for (int i = 2; i <= 220; i++)
                {
                    ws.AddRow(i, "North America", (long)i * 100L, 42UL, 12.50m, (i & 1) == 0, fixedDate, i * 1.25);
                }
            });

        // Act
        byte[] xlsxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData read = MorionDocument.ReadWorkbook(xlsxBytes);
        WorksheetReadData sheet = read.Sheets[0];

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("  Leading & <Trailing> \"Quote\"  ", sheet.GetCell("B2")!.AsString());
        Assert.IsTrue(sheet.GetCell("C2")!.TryGetInt64(out long actualI64));
        Assert.AreEqual(exactInt64, actualI64);
        Assert.AreEqual("18446744073709551615", sheet.GetCell("D2")!.AsString());
        Assert.IsTrue(sheet.GetCell("E2")!.TryGetDecimal(out decimal actualDec));
        Assert.AreEqual(exactDecimal, actualDec);
        Assert.IsTrue(sheet.GetCell("F2")!.TryGetBoolean(out bool actualBool));
        Assert.IsTrue(actualBool);
        Assert.AreEqual(221, sheet.Rows.Count);
    }

    /// <summary>
    /// 測試先透過緊湊 <c>AddHeaderRow</c> 與 <c>AddRow</c> 新增資料列，再混合呼叫 <c>Cell</c> 公式、空列自訂列高、欄格式與合併儲存格時，應自動實體化並重算快取公式值且通過 OpenXmlValidator 零錯誤驗證（正面混合模式測試）。
    /// </summary>
    [TestMethod]
    public void Given_CompactRowsMixedWithExplicitFormulaCellsAndEmptyCustomRowHeight_When_BuildingWorkbook_Then_MaterializesEvaluatesAndValidatesZeroErrors()
    {
        // Arrange
        WorkbookBuilder builder = MorionDocument.CreateWorkbook()
            .AddNamedRange("MetricValues", "'Summary'!$B$2:$B$4")
            .AddSheet("Summary", ws => ws
                .ColumnFormat("B", "NT$ #,##0.00")
                .AddHeaderRow("Category", "Amount")
                .AddRow("Alpha", 125.5)
                .AddRow("Beta", 274.5)
                .AddRow("Gamma", 100.0)
                .Cell("A5", c => c.Text("Total").Bold())
                .Cell("B5", c => c.Formula("=SUM(MetricValues)").Bold())
                .RowHeight(8, 30.0)
                .MergeCells("A7:B7"));

        // Act
        byte[] xlsxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData read = MorionDocument.ReadWorkbook(xlsxBytes);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(read.GetSheet("Summary").GetCell("B5")!.TryGetDouble(out double sumVal));
        Assert.AreEqual(500.0, sumVal, 1e-12);
        Assert.AreEqual(30.0, read.GetSheet("Summary").RowHeights[8], 1e-9);
    }

    /// <summary>
    /// 測試套用內建佈景主題重複建置活頁簿時，快取之 <c>xl/theme/theme1.xml</c> 位元組應完整寫入封包並通過 OpenXmlValidator 零錯誤驗證（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_PresetThemeAppliedAcrossMultipleWorkbooks_When_BuildingPackages_Then_EmitsValidThemePartWithZeroSdkErrors()
    {
        // Arrange
        byte[] firstBuild = MorionDocument.CreateWorkbook()
            .WithTheme("FluentLight")
            .AddSheet("First", ws => ws.AddHeaderRow("K", "V").AddRow("One", 1))
            .ToBytes();
        WorkbookBuilder secondBuilder = MorionDocument.CreateWorkbook()
            .WithTheme("FluentLight")
            .WithTabColorOnFirstSheetHelper();

        // Act
        byte[] secondBuild = secondBuilder.ToBytes();
        List<string> firstErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(firstBuild, OoxmlDocumentKind.Spreadsheet);
        List<string> secondErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(secondBuild, OoxmlDocumentKind.Spreadsheet);
        using var zip = new ZipArchive(new MemoryStream(secondBuild), ZipArchiveMode.Read);
        ZipArchiveEntry? themeEntry = zip.GetEntry("xl/theme/theme1.xml");

        // Assert
        Assert.AreEqual(0, firstErrors.Count, string.Join(Environment.NewLine, firstErrors));
        Assert.AreEqual(0, secondErrors.Count, string.Join(Environment.NewLine, secondErrors));
        Assert.IsNotNull(themeEntry);
    }

    /// <summary>
    /// 測試直接快路徑封裝中若定義名稱（NamedRange）指向不存在之區域工作表名稱，應於建置時立即拋出 <see cref="InvalidOperationException"/>（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_NamedRangeWithUnknownLocalSheetInFastPackage_When_ToBytes_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        WorkbookBuilder builder = MorionDocument.CreateWorkbook()
            .AddNamedRange("ScopedInvalid", "A1:A5", localSheetName: "MissingSheet")
            .AddSheet("ActualSheet", ws => ws.AddHeaderRow("Key", "Col").AddRow("Row1", 10));

        // Act
        Action act = () => _ = builder.ToBytes();

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>
    /// 測試密集常數網格與直接範圍快路徑在執行 <c>SUM</c>、<c>AVERAGE</c>、<c>SUMPRODUCT</c>、<c>SUMIFS</c>、<c>COUNTIF</c>、<c>XLOOKUP</c>、<c>INDEX</c>/<c>MATCH</c>、<c>XMATCH</c>、<c>NPV</c>、<c>LET</c> 與 <c>LAMBDA</c> 時回傳精確數值（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_DenseInMemorySheets_When_EvaluatingFastAreaAggregatesLookupsAndLambdas_Then_ComputesExactResults()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Data",
            [
                new(1, 1, SpreadsheetReadValueType.Text, "SKU-101"), new(1, 2, SpreadsheetReadValueType.Text, "Europe"), new(1, 3, SpreadsheetReadValueType.Number, null, NumericValue: 4.0), new(1, 4, SpreadsheetReadValueType.Number, null, NumericValue: 25.0),
                new(2, 1, SpreadsheetReadValueType.Text, "SKU-102"), new(2, 2, SpreadsheetReadValueType.Text, "APAC"),   new(2, 3, SpreadsheetReadValueType.Number, null, NumericValue: 6.0), new(2, 4, SpreadsheetReadValueType.Number, null, NumericValue: 50.0),
                new(3, 1, SpreadsheetReadValueType.Text, "SKU-103"), new(3, 2, SpreadsheetReadValueType.Text, "Europe"), new(3, 3, SpreadsheetReadValueType.Number, null, NumericValue: 2.0), new(3, 4, SpreadsheetReadValueType.Number, null, NumericValue: 75.0)
            ]),
            new("Calc",
            [
                new(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "=SUM(Data!C1:C3)"),
                new(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=AVERAGE(Data!D1:D3)"),
                new(1, 3, SpreadsheetReadValueType.Empty, null, Formula: "=SUMPRODUCT(Data!C1:C3, Data!D1:D3)"),
                new(1, 4, SpreadsheetReadValueType.Empty, null, Formula: "=SUMIFS(Data!D1:D3, Data!B1:B3, \"Europe\")"),
                new(1, 5, SpreadsheetReadValueType.Empty, null, Formula: "=COUNTIF(Data!B1:B3, \"Europe\")"),
                new(2, 1, SpreadsheetReadValueType.Empty, null, Formula: "=XLOOKUP(\"SKU-102\", Data!A1:A3, Data!D1:D3, 0)"),
                new(2, 2, SpreadsheetReadValueType.Empty, null, Formula: "=INDEX(Data!D1:D3, MATCH(\"SKU-103\", Data!A1:A3, 0))"),
                new(2, 3, SpreadsheetReadValueType.Empty, null, Formula: "=XMATCH(\"SKU-102\", Data!A1:A3)"),
                new(2, 4, SpreadsheetReadValueType.Empty, null, Formula: "=LET(x, SUM(Data!C1:C3), y, 2.5, ROUND(x * y, 2))"),
                new(2, 5, SpreadsheetReadValueType.Empty, null, Formula: "=LAMBDA(a, b, SQRT(a*a + b*b))(3, 4)")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            MorionDocument.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(12.0, results[("Calc", 1, 1)].NumberValue, 1e-12);
        Assert.AreEqual(50.0, results[("Calc", 1, 2)].NumberValue, 1e-12);
        Assert.AreEqual(550.0, results[("Calc", 1, 3)].NumberValue, 1e-12);
        Assert.AreEqual(100.0, results[("Calc", 1, 4)].NumberValue, 1e-12);
        Assert.AreEqual(2.0, results[("Calc", 1, 5)].NumberValue, 1e-12);
        Assert.AreEqual(50.0, results[("Calc", 2, 1)].NumberValue, 1e-12);
        Assert.AreEqual(75.0, results[("Calc", 2, 2)].NumberValue, 1e-12);
        Assert.AreEqual(2.0, results[("Calc", 2, 3)].NumberValue, 1e-12);
        Assert.AreEqual(30.0, results[("Calc", 2, 4)].NumberValue, 1e-12);
        Assert.AreEqual(5.0, results[("Calc", 2, 5)].NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試直接範圍快路徑在 <c>SUMIFS</c>、<c>SUMPRODUCT</c> 維度不一致、<c>MATCH</c> 傳入二維範圍以及 <c>LAMBDA</c> 參數名稱重複時，應精準回傳對應之 Excel 錯誤碼（反面邊界測試）。
    /// </summary>
    [TestMethod]
    public void Given_InvalidDimensionsOrDuplicateLambdaParams_When_EvaluatingFastPathFormulas_Then_ReturnsExpectedExcelErrorCodes()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Data",
            [
                new(1, 1, SpreadsheetReadValueType.Number, null, NumericValue: 10.0),
                new(1, 2, SpreadsheetReadValueType.Number, null, NumericValue: 20.0),
                new(2, 1, SpreadsheetReadValueType.Number, null, NumericValue: 30.0),
                new(2, 2, SpreadsheetReadValueType.Number, null, NumericValue: 40.0)
            ]),
            new("Err",
            [
                new(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "=SUMIFS(Data!A1:A2, Data!B1:B3, \">0\")"),
                new(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=SUMPRODUCT(Data!A1:A2, Data!B1:B3)"),
                new(1, 3, SpreadsheetReadValueType.Empty, null, Formula: "=MATCH(10, Data!A1:B2, 0)"),
                new(1, 4, SpreadsheetReadValueType.Empty, null, Formula: "=LAMBDA(x, X, x + 1)(5)")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            MorionDocument.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(FormulaValue.ValueError, results[("Err", 1, 1)].ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, results[("Err", 1, 2)].ErrorCode);
        Assert.AreEqual(FormulaValue.NotAvailableError, results[("Err", 1, 3)].ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, results[("Err", 1, 4)].ErrorCode);
    }
}

file static class WorkbookTestExtensions
{
    public static WorkbookBuilder WithTabColorOnFirstSheetHelper(this WorkbookBuilder builder) =>
        builder.AddSheet("Themed", ws => ws
            .WithTabColor("#0F6CBD")
            .PageSetup(ps => ps.A4().Landscape().FitToWidth(1))
            .AddHeaderRow("Metric", "Value")
            .AddRow("Throughput", 142.8));
}
