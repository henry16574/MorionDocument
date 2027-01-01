using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Spreadsheet.StandaloneTests;

/// <summary>
/// 驗證 Cycle 3 跨層覆核所修復之 Morion.Document.Spreadsheet 4 項公式引擎與 A1 重寫缺陷（#1–#4 in #292）。
/// </summary>
[TestClass]
public sealed class SpreadsheetLocaleRichDataAndSpanTests
{
    private static InMemorySpreadsheetCell Txt(int row, int col, string text) =>
        new(row, col, SpreadsheetReadValueType.Text, text);

    private static InMemorySpreadsheetCell Num(int row, int col, double value) =>
        new(row, col, SpreadsheetReadValueType.Number, value.ToString(System.Globalization.CultureInfo.InvariantCulture), NumericValue: value);

    /// <summary>
    /// 驗證 GETPIVOTDATA 對交叉表「Count of ...」單筆精準篩選回傳儲存格計數值，部分篩選則加總所有符合明細列計數值（#1）。
    /// </summary>
    [TestMethod]
    public void Given_CrossTabCountOfSalesPivot_When_EvaluatingGetPivotData_Then_ReturnsExactCellOrSumOfCounts()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("P",
            [
                Txt(1, 1, "Count of Sales"), Txt(1, 3, "Year"),
                Txt(2, 1, "Region"), Txt(2, 2, "Product"), Num(2, 3, 2024), Txt(2, 4, "Grand Total"),
                Txt(3, 1, "East"), Txt(3, 2, "Apple"), Num(3, 3, 7), Num(3, 4, 7),
                Txt(4, 1, "East"), Txt(4, 2, "Banana"), Num(4, 3, 3), Num(4, 4, 3),
                Txt(5, 1, "Grand Total"), Num(5, 3, 10), Num(5, 4, 10)
            ])
        ];

        // Act
        FormulaValue exact = SpreadsheetFormulaEvaluator.EvaluateFormula(
            sheets, "P", "=GETPIVOTDATA(\"Count of Sales\", A1, \"Region\", \"East\", \"Product\", \"Apple\", \"Year\", 2024)");
        FormulaValue partial = SpreadsheetFormulaEvaluator.EvaluateFormula(
            sheets, "P", "=GETPIVOTDATA(\"Count of Sales\", A1, \"Region\", \"East\", \"Year\", 2024)");

        // Assert
        Assert.IsFalse(exact.IsError);
        Assert.AreEqual(7.0, exact.NumberValue, 1e-9);
        Assert.IsFalse(partial.IsError);
        Assert.AreEqual(10.0, partial.NumberValue, 1e-9);
    }

    /// <summary>
    /// 驗證 FORECAST.ETS、FORECAST.ETS.CONFINT 與 FORECAST.ETS.STAT 面對造成全部網格 MSE 溢位為 +Infinity 之極端數列時不拋出 NullReferenceException（#2）。
    /// </summary>
    [TestMethod]
    public void Given_ExtremeSeriesOverflowingGridMse_When_EvaluatingForecastEtsFamily_Then_DoesNotThrowNullReferenceException()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("S", [])];

        // Act
        FormulaValue ets = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=FORECAST.ETS(4, {0; 1E200; 0}, {1; 2; 3}, 0)");
        FormulaValue conf = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=FORECAST.ETS.CONFINT(4, {0; 1E200; 0}, {1; 2; 3}, 0.95, 0)");
        FormulaValue stat = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=FORECAST.ETS.STAT({0; 1E200; 0}, {1; 2; 3}, 7, 0)");
        FormulaValue huge = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=FORECAST.ETS(4, {1E308; -1E308; 1E308}, {1; 2; 3}, 0)");

        // Assert
        Assert.IsTrue(!ets.IsError || ets.ErrorCode == FormulaValue.NumError);
        Assert.AreEqual(FormulaValue.NumError, conf.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, stat.ErrorCode);
        Assert.IsTrue(!huge.IsError || huge.ErrorCode == FormulaValue.NumError);
    }

    /// <summary>
    /// 驗證 A1FormulaReferenceRewriter 遇到冒號右側為超界 A1 樣式定義名稱（P0、YTD1）時不吞併冒號，正確位移與更名左側參照（#3）。
    /// </summary>
    [TestMethod]
    public void Given_FormulaWithOutOfBoundsDefinedNameAfterColon_When_ShiftingAndRenamingSheet_Then_UpdatesLeftReferenceAccurately()
    {
        // Arrange
        const string p0Formula = "=SUM(A1:P0)";
        const string ytdFormula = "=SUM(A1:YTD1)";
        const string sheetFormula = "=Raw!A1:YTD1";

        // Act
        string shiftedP0 = A1FormulaReferenceRewriter.ShiftOnRowInsert(p0Formula, 1, 1);
        string shiftedYtd = A1FormulaReferenceRewriter.ShiftOnRowInsert(ytdFormula, 1, 1);
        string renamed = A1FormulaReferenceRewriter.RenameSheet(sheetFormula, "Raw", "Data");

        // Assert
        Assert.AreEqual("=SUM(A2:P0)", shiftedP0);
        Assert.AreEqual("=SUM(A2:YTD1)", shiftedYtd);
        Assert.AreEqual("=Data!A1:YTD1", renamed);
    }

    /// <summary>
    /// 驗證複數工程函式（IMAGINARY、IMARGUMENT、IMREAL、IMEXP）遇到非有限字串（Infinity、-Infinity、Infinityi、NaNi）時回傳 #NUM!（#4）。
    /// </summary>
    [TestMethod]
    public void Given_NonFiniteComplexStrings_When_EvaluatingComplexFunctions_Then_ReturnsNumError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("C", [])];

        // Act
        FormulaValue imagInf = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMAGINARY(\"Infinity\")");
        FormulaValue argInf = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMARGUMENT(\"Infinity\")");
        FormulaValue realInfI = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMREAL(\"Infinityi\")");
        FormulaValue expNegInf = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMEXP(\"-Infinity\")");
        FormulaValue realNaN = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMREAL(\"1+NaNi\")");

        // Assert
        Assert.AreEqual(FormulaValue.NumError, imagInf.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, argInf.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, realInfI.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, expNegInf.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, realNaN.ErrorCode);
    }
}
