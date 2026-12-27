using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 Step 7A Excel 公式引擎修復：GROUPBY/PIVOTBY 小計與表頭、PERCENTOF、TEXT 分數格式、
/// 資料庫計算準則、極小尺度矩陣求逆/行列式、AVERAGEIF 錨定、整欄整列 ROWS/COLUMNS、
/// 0^0、溢出縮小清理與 A1FormulaReferenceRewriter 引號工作表改名。
/// </summary>
[TestClass]
public sealed class ExcelFormulaEngineRegressionTests
{
    /// <summary>驗證 GROUPBY 在 totalDepth=2 時會依群組輸出層級小計與總計列。</summary>
    [TestMethod]
    public void Given_TwoLevelGroupData_When_EvaluatingGroupByWithSubtotals_Then_ProducesSubtotalsAndGrandTotal()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sales", ws => ws
                .AddRow("Region", "City", "Rev")
                .AddRow("North", "Taipei", 100)
                .AddRow("North", "Keelung", 50)
                .AddRow("South", "Kaohsiung", 200)
                .Cell("A5", c => c.Formula("GROUPBY(A2:B4,C2:C4,SUM,0,2)")))
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(xlsx);

        // Assert
        WorksheetReadData sheet = read.Sheets[0];
        var nums = new List<double>();
        for (int r = 5; r <= 12; r++)
        {
            if (double.TryParse(GetCellText(sheet, r, 3), NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                nums.Add(v);
            }
        }

        CollectionAssert.Contains(nums, 150.0);
        CollectionAssert.Contains(nums, 350.0);
    }

    /// <summary>驗證 PIVOTBY 指定 fieldHeaders=3 與小計參數時會輸出正確欄標頭與彙總數值。</summary>
    [TestMethod]
    public void Given_SalesTable_When_EvaluatingPivotByWithHeadersAndTotals_Then_ProducesExpectedCrossTabValues()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Pivot", ws => ws
                .AddRow("Region", "Quarter", "Amt")
                .AddRow("East", "Q1", 40)
                .AddRow("East", "Q2", 60)
                .AddRow("West", "Q1", 25)
                .Cell("A5", c => c.Formula("PIVOTBY(A1:A4,B1:B4,C1:C4,SUM,3,1)")))
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(xlsx);

        // Assert
        WorksheetReadData sheet = read.Sheets[0];
        Assert.AreEqual("Quarter", GetCellText(sheet, 5, 2));
        Assert.AreEqual("Region", GetCellText(sheet, 6, 1));
        Assert.AreEqual("Q1", GetCellText(sheet, 6, 2));
        Assert.AreEqual("Q2", GetCellText(sheet, 6, 3));
        Assert.AreEqual("125", GetCellText(sheet, 9, 4));
    }

    /// <summary>驗證 PERCENTOF 函式計算子集總和佔全體總和的比例。</summary>
    [TestMethod]
    public void Given_SubsetAndAllRanges_When_EvaluatingPercentOf_Then_ReturnsExactRatio()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Pct", ws => ws
                .AddRow(25, 75)
                .Cell("C1", c => c.Formula("PERCENTOF(A1:A1,A1:B1)")))
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(xlsx);

        // Assert
        double ratio = double.Parse(GetCellText(read.Sheets[0], 1, 3)!, CultureInfo.InvariantCulture);
        Assert.AreEqual(0.25, ratio, 1e-9);
    }

    /// <summary>驗證 TEXT 函式支援分數格式碼（# ?/?）並正確輸出混合分數。</summary>
    [TestMethod]
    public void Given_DecimalValue_When_FormattingWithTextFractionFormat_Then_ReturnsMixedFractionString()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Fmt", ws => ws
                .Cell("A1", c => c.Formula("TEXT(1.25,\"# ?/?\")"))
                .Cell("B1", c => c.Formula("TEXT(0.375,\"# ?/?\")")))
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(xlsx);

        // Assert
        Assert.AreEqual("1 1/4", GetCellText(read.Sheets[0], 1, 1)?.Trim());
        Assert.AreEqual("3/8", GetCellText(read.Sheets[0], 1, 2)?.Trim());
    }

    /// <summary>驗證 DSUM 支援空標頭之計算準則列（公式準則）。</summary>
    [TestMethod]
    public void Given_DatabaseWithComputedFormulaCriteria_When_EvaluatingDsum_Then_SumsMatchingRowsOnly()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Db", ws => ws
                .AddRow("Item", "Price", "Qty")
                .AddRow("A", 10, 5)
                .AddRow("B", 20, 4)
                .AddRow("C", 15, 2)
                .Cell("E1", c => c.Text(string.Empty))
                .Cell("E2", c => c.Formula("B2*C2>60"))
                .Cell("A5", c => c.Formula("DSUM(A1:C4,\"Price\",E1:E2)")))
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(xlsx);

        // Assert
        Assert.AreEqual("20", GetCellText(read.Sheets[0], 5, 1));
    }

    /// <summary>驗證極小尺度矩陣（1e-5 數量級）執行 MDETERM 與 MINVERSE 時不會誤判奇異矩陣。</summary>
    [TestMethod]
    public void Given_SmallScaleInvertibleMatrix_When_EvaluatingMdetermAndMinverse_Then_ComputesAccurateInverse()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Mat", ws => ws
                .AddRow(1e-5, 0)
                .AddRow(0, 2e-5)
                .Cell("A3", c => c.Formula("MDETERM(A1:B2)"))
                .Cell("A4", c => c.Formula("INDEX(MINVERSE(A1:B2),1,1)")))
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(xlsx);

        // Assert
        double det = double.Parse(GetCellText(read.Sheets[0], 3, 1)!, CultureInfo.InvariantCulture);
        double inv11 = double.Parse(GetCellText(read.Sheets[0], 4, 1)!, CultureInfo.InvariantCulture);
        Assert.AreEqual(2e-10, det, 1e-16);
        Assert.AreEqual(1e5, inv11, 1e-3);
    }

    /// <summary>驗證 AVERAGEIF 在 average_range 尺寸小於 criteria_range 時會以左上角對齊擴展錨定。</summary>
    [TestMethod]
    public void Given_MismatchedAverageRangeSize_When_EvaluatingAverageIf_Then_AnchorsFromTopLeftLikeExcel()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Avg", ws => ws
                .AddRow("Yes", 10)
                .AddRow("No", 99)
                .AddRow("Yes", 30)
                .Cell("A4", c => c.Formula("AVERAGEIF(A1:A3,\"Yes\",B1)")))
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(xlsx);

        // Assert
        double avg = double.Parse(GetCellText(read.Sheets[0], 4, 1)!, CultureInfo.InvariantCulture);
        Assert.AreEqual(20.0, avg, 1e-9);
    }

    /// <summary>驗證整欄 ROWS(A:A) 回傳 1048576、整列 COLUMNS(1:1) 回傳 16384，且 0^0 回傳 #NUM!。</summary>
    [TestMethod]
    public void Given_FullRowColumnAndZeroPowerZeroFormulas_When_Evaluated_Then_MatchExcelSpec()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Spec", ws => ws
                .Cell("A1", c => c.Formula("ROWS(A:A)"))
                .Cell("B1", c => c.Formula("COLUMNS(1:1)"))
                .Cell("C1", c => c.Formula("0^0")))
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(xlsx);

        // Assert
        Assert.AreEqual("1048576", GetCellText(read.Sheets[0], 1, 1));
        Assert.AreEqual("16384", GetCellText(read.Sheets[0], 1, 2));
        Assert.AreEqual("#NUM!", GetCellText(read.Sheets[0], 1, 3));
    }

    /// <summary>驗證動態陣列公式溢出範圍縮小時，重算必須清除原先殘留的舊溢出儲存格。</summary>
    [TestMethod]
    public void Given_DynamicArraySpillShrinkingFrom3To1_When_ReEvaluated_Then_ClearsStaleSpillCells()
    {
        // Arrange
        byte[] initial = MorionDocument.CreateWorkbook()
            .AddSheet("Spill", ws => ws
                .AddRow(3)
                .Cell("A2", c => c.Formula("SEQUENCE(A1)")))
            .ToBytes();
        byte[] evaluatedInitial = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(initial);
        byte[] shrunk = MorionDocument.OpenWorkbookTemplate(evaluatedInitial)
            .SetCellValue("Spill", "A1", 1)
            .ToBytes();

        // Act
        WorkbookReadData read = EvaluateAndRead(shrunk);

        // Assert
        Assert.AreEqual("1", GetCellText(read.Sheets[0], 2, 1));
        Assert.IsTrue(string.IsNullOrEmpty(GetCellText(read.Sheets[0], 3, 1)));
        Assert.IsTrue(string.IsNullOrEmpty(GetCellText(read.Sheets[0], 4, 1)));
    }

    /// <summary>驗證 A1FormulaReferenceRewriter.ShiftOnRowDelete 遇被刪除引號工作表目標時輸出 #REF!，且 RenameSheet 同步改寫引號與 3D 工作表名稱。</summary>
    [TestMethod]
    public void Given_QuotedAnd3DSheetFormulas_When_RenamedAndRowDeleted_Then_RewritesSheetNamesAndEmitsRefError()
    {
        // Arrange
        const string formula = "SUM('Q1 Sales'!A2:A4)+SUM('Q1 Sales:Summary'!B2)";

        // Act
        string renamed = A1FormulaReferenceRewriter.RenameSheet(formula, "Q1 Sales", "Q2 Sales");
        string deleted = A1FormulaReferenceRewriter.ShiftOnRowDelete("'Q2 Sales'!A2", deleteAtRow1Based: 2, count: 1, targetSheetName: "Q2 Sales", formulaSheetName: "Other");

        // Assert
        Assert.AreEqual("SUM('Q2 Sales'!A2:A4)+SUM('Q2 Sales:Summary'!B2)", renamed);
        Assert.AreEqual("#REF!", deleted);
    }

    private static WorkbookReadData EvaluateAndRead(byte[] xlsx)
    {
        byte[] evaluated = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(xlsx);
        return MorionDocument.ReadWorkbook(evaluated);
    }

    private static string? GetCellText(WorksheetReadData sheet, int row1Based, int col1Based)
    {
        SpreadsheetCellData? cell = sheet.GetCell(row1Based, col1Based);
        return cell?.RawValue;
    }
}
