using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Spreadsheet;
using Morion.Document.Styling;
using Morion.Document.Templates;

namespace Morion.Document.Spreadsheet.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Spreadsheet</c> 在無 PDF、Word、Presentation 與 umbrella 相依下的獨立隔離與核心功能。
/// </summary>
[TestClass]
public sealed class SpreadsheetStandaloneIsolationTests
{
    private static readonly string[] ForbiddenAssemblies =
    [
        "Morion.Document",
        "Morion.Document.Pdf",
        "Morion.Document.Wordprocessing",
        "Morion.Document.Presentation"
    ];

    /// <summary>
    /// 驗證獨立使用 <see cref="WorkbookBuilder"/> 建立含 SUM/AVERAGE 公式的工作簿時，會自動評估快取值並支援 <see cref="WorkbookReader"/> 回讀。
    /// </summary>
    [TestMethod]
    public void Given_StandaloneWorkbookBuilder_When_BuildingWithFormulas_Then_EvaluatesCachedValuesAndRoundTrips()
    {
        // Arrange
        var builder = new WorkbookBuilder()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddSheet("Metrics", ws =>
            {
                ws.AddRow(10);
                ws.AddRow(20);
                ws.AddRow(30);
                ws.Cell("B1", c => c.Formula("=SUM(A1:A3)"));
                ws.Cell("B2", c => c.Formula("=AVERAGE(A1:A3)"));
            });

        // Act
        byte[] xlsxBytes = builder.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(xlsxBytes);
        WorksheetReadData sheet = read.GetSheet("Metrics");
        bool hasSum = sheet.GetCell("B1")!.TryGetDouble(out double sum);
        bool hasAvg = sheet.GetCell("B2")!.TryGetDouble(out double avg);

        // Assert
        Assert.IsTrue(hasSum);
        Assert.IsTrue(hasAvg);
        Assert.AreEqual(60.0, sum, 1e-6);
        Assert.AreEqual(20.0, avg, 1e-6);
    }

    /// <summary>
    /// 驗證獨立 Spreadsheet 套件可直接透過 <see cref="WorkbookTemplateEditor"/> 修改儲存格並透過 <c>OoxmlCommon</c> 讀寫 <c>.thmx</c> 主題。
    /// </summary>
    [TestMethod]
    public void Given_StandaloneWorkbookAndThmx_When_EditingTemplateAndLoadingTheme_Then_WorksWithoutUmbrella()
    {
        // Arrange
        byte[] baseXlsx = new WorkbookBuilder()
            .AddSheet("Data", ws =>
            {
                ws.AddRow(100);
                ws.Cell("B1", c => c.Formula("=A1*2"));
            })
            .ToBytes();

        string tempThmx = Path.Combine(Path.GetTempPath(), $"morion-sheet-theme-{Guid.NewGuid():N}.thmx");
        File.WriteAllBytes(tempThmx, OoxmlThemePresets.FluentLight.ToThmxBytes());

        try
        {
            // Act
            OoxmlTheme loadedTheme = OoxmlTheme.Load(tempThmx);
            WorkbookTemplateEditor editor = WorkbookTemplateEditor.Open(baseXlsx);
            byte[] edited = editor.SetCellValue("Data", "A1", 250).ToBytes();
            WorkbookReadData read = WorkbookReader.Read(edited);
            bool hasUpdated = read.GetSheet("Data").GetCell("B1")!.TryGetDouble(out double updatedVal);

            // Assert
            Assert.IsNotNull(loadedTheme);
            Assert.IsTrue(hasUpdated);
            Assert.AreEqual(500.0, updatedVal, 1e-6);
        }
        finally
        {
            if (File.Exists(tempThmx)) File.Delete(tempThmx);
        }
    }

    /// <summary>
    /// 驗證傳入含巨集的 <c>.xlsm</c> 主題或檔案路徑時會拒絕並拋出 <see cref="NotSupportedException"/>。
    /// </summary>
    [TestMethod]
    public void Given_MacroEnabledXlsmPath_When_CallingOoxmlThemeLoad_Then_ThrowsNotSupportedException()
    {
        // Arrange
        string macroPath = Path.Combine(Path.GetTempPath(), $"morion-macro-{Guid.NewGuid():N}.xlsm");

        // Act & Assert
        Assert.ThrowsException<NotSupportedException>(() => OoxmlTheme.Load(macroPath));
    }

    /// <summary>
    /// 驗證 <c>Morion.Document.Spreadsheet</c> 的靜態參考與執行期已載入組件皆不含 PDF、Word、Presentation 或 umbrella。
    /// </summary>
    [TestMethod]
    public void Given_StandaloneSpreadsheetProcess_When_InspectingAssemblies_Then_NoOtherFormatOrUmbrellaLoadedOrReferenced()
    {
        // Arrange
        Assembly sheetAssembly = typeof(WorkbookBuilder).Assembly;

        // Act
        string[] referencedNames = sheetAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();
        string[] loadedNames = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name ?? string.Empty)
            .ToArray();

        // Assert
        foreach (string forbidden in ForbiddenAssemblies)
        {
            Assert.IsFalse(referencedNames.Contains(forbidden, StringComparer.OrdinalIgnoreCase), $"Unexpected reference: {forbidden}");
            Assert.IsFalse(loadedNames.Contains(forbidden, StringComparer.OrdinalIgnoreCase), $"Unexpected loaded assembly: {forbidden}");
        }
    }

    /// <summary>
    /// 驗證透過 <see cref="MorionSpreadsheet"/> 門面可獨立執行 HTML 轉換、C# 程式碼匯出與記憶體批次公式計算。
    /// </summary>
    [TestMethod]
    public void Given_StandaloneWorkbook_When_CallingMorionSpreadsheetHtmlCSharpAndEvaluateAll_Then_AllSucceed()
    {
        // Arrange
        byte[] xlsxBytes = MorionSpreadsheet.Create()
            .AddSheet("Summary", ws =>
            {
                ws.AddRow("Item", "Amount");
                ws.AddRow("Alpha", 15);
                ws.AddRow("Beta", 25);
                ws.Cell("B4", c => c.Formula("=SUM(B2:B3)"));
            })
            .ToBytes();
        var inMemory = new InMemoryWorksheet(
            "Calc",
            [
                new InMemorySpreadsheetCell(1, 1, SpreadsheetReadValueType.Number, "10"),
                new InMemorySpreadsheetCell(2, 1, SpreadsheetReadValueType.Number, "30"),
                new InMemorySpreadsheetCell(3, 1, SpreadsheetReadValueType.Number, null, "=SUM(A1:A2)")
            ]);

        // Act
        string html = MorionSpreadsheet.ConvertToHtml(xlsxBytes);
        DocumentCSharpExportResult csharp = MorionSpreadsheet.ConvertToCSharp(xlsxBytes);
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> evaluated =
            MorionSpreadsheet.EvaluateAllFormulas([inMemory]);

        // Assert
        StringAssert.Contains(html, "Summary");
        StringAssert.Contains(html, "Alpha");
        Assert.IsFalse(string.IsNullOrWhiteSpace(csharp.Code));
        Assert.IsTrue(evaluated.TryGetValue(("Calc", 3, 1), out FormulaValue total));
        Assert.AreEqual(40.0, total.NumberValue, 1e-6);
    }
}
