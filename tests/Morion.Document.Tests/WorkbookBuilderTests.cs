using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

[TestClass]
public sealed class WorkbookBuilderTests
{
    private static readonly string[] RawTableHeaders = { "ID", "Metric", "Score" };

    /// <summary>
    /// 測試完整工作簿（含多工作表、凍結窗格、自動篩選、欄寬、自動欄寬、列高、合併儲存格、日期/數字/公式/布林儲存格、自訂格式與圖片）應通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_RichWorkbookWithFormulasStylesAndImages_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(32, 24);
        var builder = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m
                .Title("Financial Report")
                .Author("Morion AIVA")
                .CreatedUtc(OoxmlTestFixtures.FixedUtc)
                .ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithDefaultFont("Microsoft JhengHei", 11)
            .AddSheet("Revenue Summary", ws => ws
                .FreezeTopRow()
                .AutoFilter("A1:D4")
                .ColumnWidths(22, 16, 14, 16)
                .ColumnFormat("B", "#,##0.00")
                .ColumnFormat(3, "0.0%")
                .AddHeaderRow("Item", "Amount", "Share", "Updated")
                .AddRow("Core License", 125000.5, 0.625, OoxmlTestFixtures.FixedUtc)
                .AddRow("Enterprise Support", 75000.0, 0.375, OoxmlTestFixtures.FixedUtc)
                .Cell("A4", c => c.Text("Total").Bold().Fill(DocumentFluentPalette.BrandPrimaryTint).Border())
                .Cell("B4", c => c.Formula("=SUM(B2:B3)").Bold().NumberFormat("#,##0.00").TopBorder(SpreadsheetBorderStyle.Thin).BottomBorder(SpreadsheetBorderStyle.Double))
                .Cell("C4", c => c.Formula("SUM(C2:C3)").Bold().NumberFormat("0.0%"))
                .Cell("D4", c => c.Boolean(true).Align(TextAlignment.Center))
                .Cell("A6", c => c.Text("Merged Executive Note").Bold().Italic().WrapText().FontColor(DocumentFluentPalette.BrandPrimary))
                .MergeCells("A6:D6")
                .RowHeight(6, 28)
                .AddImage(png, fromCol1Based: 1, fromRow1Based: 8, widthPx: 64, heightPx: 48)
                .PageSetup(ps => ps.A4().Landscape().FitToWidth(1)))
            .AddSheet("Raw Data / [Metrics]", ws => ws
                .FreezePanes(1, 1)
                .AutoFitColumns()
                .AddTable(
                    RawTableHeaders,
                    new object?[][]
                    {
                        new object?[] { 1, "Latency", 12.4 },
                        new object?[] { 2, "Throughput", 99.8 }
                    }));

        // Act
        byte[] xlsxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試未顯式設定欄寬之極簡工作表不應產生空 cols 標籤，且應通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_MinimalWorkbookWithoutColumnWidths_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors()
    {
        // Arrange
        var builder = MorionDocument.CreateWorkbook()
            .AddSheet("Minimal", ws => ws.AddRow("Hello", 42, true));

        // Act
        byte[] xlsxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試未加上引號之多字元貨幣前綴與中文單位數字格式碼會自動加上雙引號，且不破壞既有標準格式與括號區域格式。
    /// </summary>
    [DataTestMethod]
    [DataRow("NT$ #,##0", "\"NT$\" #,##0")]
    [DataRow("\"NT$\" #,##0", "\"NT$\" #,##0")]
    [DataRow("[$NT$-404] #,##0", "[$NT$-404] #,##0")]
    [DataRow("yyyy-mm-dd", "yyyy-mm-dd")]
    [DataRow("yyyy/mm/dd hh:mm:ss", "yyyy/mm/dd hh:mm:ss")]
    [DataRow("h:mm AM/PM", "h:mm AM/PM")]
    [DataRow("0.00E+00", "0.00E+00")]
    [DataRow("0.0%", "0.0%")]
    [DataRow("yyyy年mm月dd日", "yyyy\"年\"mm\"月\"dd\"日\"")]
    public void Given_ExcelFormatCode_When_NormalizingForStylesXml_Then_QuotesOnlyUnquotedLiterals(
        string input,
        string expected)
    {
        // Arrange
        // Act
        string actual = SpreadsheetStylesRegistry.NormalizeExcelFormatCode(input);

        // Assert
        Assert.AreEqual(expected, actual);
    }

    /// <summary>
    /// 測試以 NT$ #,##0 建立工作簿時，xl/styles.xml 應正確轉義引號並通過 OpenXmlValidator 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithUnquotedNtDollarFormat_When_BuildingAndValidating_Then_StylesXmlQuotesPrefixWithZeroSdkErrors()
    {
        // Arrange
        var builder = MorionDocument.CreateWorkbook()
            .AddSheet("Budget", ws => ws
                .AddHeaderRow("Department", "Amount")
                .AddRow("R&D", 1250000)
                .Cell("B3", c => c.Formula("SUM(B2:B2)").NumberFormat("NT$ #,##0"))
                .ColumnFormat("B", "NT$ #,##0"));

        // Act
        byte[] xlsxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);
        using var ms = new MemoryStream(xlsxBytes);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? stylesEntry = archive.GetEntry("xl/styles.xml");
        Assert.IsNotNull(stylesEntry);
        using var reader = new StreamReader(stylesEntry.Open(), Encoding.UTF8);
        string stylesXml = reader.ReadToEnd();

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        StringAssert.Contains(stylesXml, "formatCode=\"&quot;NT$&quot; #,##0\"", StringComparison.Ordinal);
    }
}
