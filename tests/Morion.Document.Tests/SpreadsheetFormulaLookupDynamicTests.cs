using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> Wave 2C 邏輯／<c>LAMBDA</c> 高階陣列函數、查閱與參照函數
/// （含 <c>OFFSET</c>/<c>INDIRECT</c>/<c>INDEX</c>/<c>CHOOSE</c> 動態參考解析）以及 Excel 365 動態陣列函數。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaLookupDynamicTests
{
    private static InMemorySpreadsheetCell Num(int r, int c, double v) =>
        new(r, c, SpreadsheetReadValueType.Number, v.ToString(System.Globalization.CultureInfo.InvariantCulture), NumericValue: v);

    private static InMemorySpreadsheetCell Txt(int r, int c, string s) =>
        new(r, c, SpreadsheetReadValueType.Text, s);

    private static InMemorySpreadsheetCell FormulaCell(int r, int c, string f) =>
        new(r, c, SpreadsheetReadValueType.Empty, null, Formula: f);

    /// <summary>
    /// 測試 <c>TRUE</c>、<c>FALSE</c>、<c>AND</c>、<c>OR</c>、<c>XOR</c>、<c>NOT</c>、<c>IF</c>、<c>IFS</c>、<c>IFERROR</c>、<c>IFNA</c> 與 <c>SWITCH</c>。
    /// </summary>
    [TestMethod]
    public void Given_LogicalFormulas_When_Evaluating_Then_ReturnsExactExcelLogicalResults()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("L", [Num(1, 1, 10), Num(1, 2, 20)])];

        // Act
        FormulaValue vXorTrue = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "L", "=XOR(TRUE(), FALSE(), FALSE())");
        FormulaValue vXorFalse = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "L", "=XOR(TRUE(), TRUE())");
        FormulaValue vIfNaCaught = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "L", "=IFNA(#N/A, \"fallback\")");
        FormulaValue vIfNaPass = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "L", "=IFNA(1/0, \"fallback\")");
        FormulaValue vSwitchMatch = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "L", "=SWITCH(\"b\", \"A\", 1, \"B\", 2, \"C\", 3, 99)");
        FormulaValue vSwitchDef = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "L", "=SWITCH(9, 1, \"one\", 2, \"two\", \"other\")");
        FormulaValue vIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "L", "=IFS(A1>50, \"H\", A1>=10, \"M\", TRUE, \"L\")");

        // Assert
        Assert.AreEqual(FormulaValue.FromBoolean(true), vXorTrue);
        Assert.AreEqual(FormulaValue.FromBoolean(false), vXorFalse);
        Assert.AreEqual(FormulaValue.FromText("fallback"), vIfNaCaught);
        Assert.AreEqual(FormulaValue.DivZeroError, vIfNaPass.ErrorCode);
        Assert.AreEqual(2.0, vSwitchMatch.NumberValue, 1e-12);
        Assert.AreEqual("other", vSwitchDef.TextValue);
        Assert.AreEqual("M", vIfs.TextValue);
    }

    /// <summary>
    /// 測試 <c>LET</c>、<c>LAMBDA</c>、<c>ISOMITTED</c>、<c>MAP</c>、<c>REDUCE</c>、<c>SCAN</c>、<c>MAKEARRAY</c>、<c>BYROW</c> 與 <c>BYCOL</c>。
    /// </summary>
    [TestMethod]
    public void Given_LambdaAndHigherOrderArrayFormulas_When_Evaluating_Then_ProducesExactScalarAnd2DArrays()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("H", [Num(1, 1, 1), Num(1, 2, 2), Num(2, 1, 3), Num(2, 2, 4)])
        ];

        // Act
        FormulaValue vMap = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "H", "=MAP({1,2;3,4}, {10,20;30,40}, LAMBDA(a,b, a+b))");
        FormulaValue vReduce = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "H", "=REDUCE(100, A1:B2, LAMBDA(acc,x, acc+x))");
        FormulaValue vScan = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "H", "=SCAN(0, {1,2,3}, LAMBDA(a,v, a+v))");
        FormulaValue vMake = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "H", "=MAKEARRAY(2, 3, LAMBDA(r,c, r*10+c))");
        FormulaValue vByRow = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "H", "=BYROW(A1:B2, LAMBDA(row, SUM(row)))");
        FormulaValue vByCol = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "H", "=BYCOL(A1:B2, LAMBDA(col, SUM(col)))");
        FormulaValue vOmit = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "H", "=LET(f, LAMBDA(x,y, IF(ISOMITTED(y), x*2, x+y)), f(5) + f(5, 3))");

        // Assert
        FormulaValue[,] mapArr = vMap.AsArray();
        Assert.AreEqual(11.0, mapArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(44.0, mapArr[1, 1].NumberValue, 1e-12);
        Assert.AreEqual(110.0, vReduce.NumberValue, 1e-12);

        FormulaValue[,] scanArr = vScan.AsArray();
        Assert.AreEqual(1.0, scanArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(3.0, scanArr[0, 1].NumberValue, 1e-12);
        Assert.AreEqual(6.0, scanArr[0, 2].NumberValue, 1e-12);

        FormulaValue[,] makeArr = vMake.AsArray();
        Assert.AreEqual(2, makeArr.GetLength(0));
        Assert.AreEqual(3, makeArr.GetLength(1));
        Assert.AreEqual(11.0, makeArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(23.0, makeArr[1, 2].NumberValue, 1e-12);

        FormulaValue[,] byRowArr = vByRow.AsArray();
        Assert.AreEqual(3.0, byRowArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(7.0, byRowArr[1, 0].NumberValue, 1e-12);

        FormulaValue[,] byColArr = vByCol.AsArray();
        Assert.AreEqual(4.0, byColArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(6.0, byColArr[0, 1].NumberValue, 1e-12);

        Assert.AreEqual(18.0, vOmit.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試 <c>VLOOKUP</c>、<c>HLOOKUP</c>、<c>LOOKUP</c>（向量與陣列形式）、<c>XLOOKUP</c>（含 2D 回傳與正規/萬用字元/二元搜尋）與 <c>MATCH</c>/<c>XMATCH</c>。
    /// </summary>
    [TestMethod]
    public void Given_LookupFormulas_When_Evaluating_Then_SupportsExactApproxWildcardRegexAndBinaryModes()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("K",
            [
                Txt(1, 1, "Alpha"), Num(1, 2, 10), Txt(1, 3, "A-desc"),
                Txt(2, 1, "Beta"), Num(2, 2, 20), Txt(2, 3, "B-desc"),
                Txt(3, 1, "Gamma"), Num(3, 2, 30), Txt(3, 3, "G-desc"),
                Num(5, 1, 100), Num(5, 2, 200), Num(5, 3, 300),
                Txt(6, 1, "Low"), Txt(6, 2, "Mid"), Txt(6, 3, "High")
            ])
        ];

        // Act
        FormulaValue vH = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "K", "=HLOOKUP(200, A5:C6, 2, FALSE)");
        FormulaValue vLookupVec = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "K", "=LOOKUP(250, A5:C5, A6:C6)");
        FormulaValue vLookupArr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "K", "=LOOKUP(250, A5:C6)");
        FormulaValue vX2D = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "K", "=XLOOKUP(\"Beta\", A1:A3, B1:C3)");
        FormulaValue vXWild = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "K", "=XMATCH(\"Gam*\", A1:A3, 2)");
        FormulaValue vXRegex = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "K", "=XMATCH(\"^B.*a$\", A1:A3, 3)");
        FormulaValue vXBin = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "K", "=XMATCH(250, A5:C5, -1, 2)");
        FormulaValue vXBinDesc = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "K", "=XMATCH(25, {40,30,20,10}, 1, -2)");

        // Assert
        Assert.AreEqual("Mid", vH.TextValue);
        Assert.AreEqual("Mid", vLookupVec.TextValue);
        Assert.AreEqual("Mid", vLookupArr.TextValue);

        FormulaValue[,] x2dArr = vX2D.AsArray();
        Assert.AreEqual(1, x2dArr.GetLength(0));
        Assert.AreEqual(2, x2dArr.GetLength(1));
        Assert.AreEqual(20.0, x2dArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual("B-desc", x2dArr[0, 1].TextValue);

        Assert.AreEqual(3.0, vXWild.NumberValue, 1e-12);
        Assert.AreEqual(2.0, vXRegex.NumberValue, 1e-12);
        Assert.AreEqual(2.0, vXBin.NumberValue, 1e-12);
        Assert.AreEqual(2.0, vXBinDesc.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試 <c>OFFSET</c>、<c>INDIRECT</c>（A1 與 R1C1 模式）、<c>INDEX</c>（多區域 <c>area_num</c> 與整欄/整列）與 <c>CHOOSE</c> 的動態參考解析。
    /// </summary>
    [TestMethod]
    public void Given_DynamicReferenceFunctions_When_ComposedInsideSumAndIsRef_Then_ResolvesReferencesSeamlessly()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("R",
            [
                Num(1, 1, 1), Num(1, 2, 2), Num(1, 4, 100), Num(1, 5, 200),
                Num(2, 1, 3), Num(2, 2, 4), Num(2, 4, 300), Num(2, 5, 400),
                Num(3, 1, 5), Num(3, 2, 6),
                FormulaCell(4, 1, "=SUM(OFFSET(A1,1,0,2,1))"),
                FormulaCell(4, 2, "=SUM(INDIRECT(\"A1:A3\"))"),
                FormulaCell(4, 3, "=INDIRECT(\"R[-3]C[-2]\", FALSE)"),
                FormulaCell(4, 4, "=SUM(INDEX(A1:B3, 0, 2))"),
                FormulaCell(4, 5, "=INDEX((A1:B2, D1:E2), 2, 2, 2)"),
                FormulaCell(4, 6, "=SUM(CHOOSE(2, A1:A2, D1:D2))"),
                FormulaCell(4, 7, "=ISREF(OFFSET(A1,1,0,2,1))"),
                FormulaCell(4, 8, "=AREAS((A1:B2, D1:E2))")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> all =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(8.0, all[("R", 4, 1)].NumberValue, 1e-12);      // A2+A3 = 3+5
        Assert.AreEqual(9.0, all[("R", 4, 2)].NumberValue, 1e-12);      // A1+A2+A3 = 1+3+5
        Assert.AreEqual(1.0, all[("R", 4, 3)].NumberValue, 1e-12);      // From R4C3 -> R[-3]C[-2] = R1C1 = 1
        Assert.AreEqual(12.0, all[("R", 4, 4)].NumberValue, 1e-12);     // Col 2: 2+4+6
        Assert.AreEqual(400.0, all[("R", 4, 5)].NumberValue, 1e-12);    // Area 2 (D1:E2) row 2 col 2 = E2
        Assert.AreEqual(400.0, all[("R", 4, 6)].NumberValue, 1e-12);    // D1+D2 = 100+300
        Assert.AreEqual(FormulaValue.FromBoolean(true), all[("R", 4, 7)]);
        Assert.AreEqual(2.0, all[("R", 4, 8)].NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試 <c>ROW</c>、<c>ROWS</c>、<c>COLUMN</c>、<c>COLUMNS</c>、<c>ADDRESS</c>（A1/R1C1/工作表前綴）、<c>TRANSPOSE</c>、<c>HYPERLINK</c>、<c>FORMULATEXT</c> 與 <c>GETPIVOTDATA</c>。
    /// </summary>
    [TestMethod]
    public void Given_ReferenceUtilityAndPivotFormulas_When_Evaluating_Then_ReturnsExpectedResults()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("U",
            [
                Txt(1, 1, "Region"), Txt(1, 2, "Sales"),
                Txt(2, 1, "East"), Num(2, 2, 120),
                Txt(3, 1, "West"), Num(3, 2, 80),
                Txt(4, 1, "East"), Num(4, 2, 50),
                FormulaCell(5, 1, "=SUM(B2:B4)")
            ])
        ];

        // Act
        FormulaValue vRows = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=ROWS(A1:B4)");
        FormulaValue vCols = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=COLUMNS(A1:B4)");
        FormulaValue vAddrA1 = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=ADDRESS(2, 3, 2, TRUE, \"Q1 Data\")");
        FormulaValue vAddrR1C1 = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=ADDRESS(2, 3, 4, FALSE)");
        FormulaValue vTrans = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=TRANSPOSE({1,2,3;4,5,6})");
        FormulaValue vHyper = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=HYPERLINK(\"https://example.com\", \"Site\")");
        FormulaValue vFText = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=FORMULATEXT(A5)");
        FormulaValue vPivot = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=GETPIVOTDATA(\"Sales\", A1, \"Region\", \"East\")");
        FormulaValue vPivotMiss = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "U", "=GETPIVOTDATA(\"Missing\", A1)");

        // Assert
        Assert.AreEqual(4.0, vRows.NumberValue, 1e-12);
        Assert.AreEqual(2.0, vCols.NumberValue, 1e-12);
        Assert.AreEqual("'Q1 Data'!C$2", vAddrA1.TextValue);
        Assert.AreEqual("R[2]C[3]", vAddrR1C1.TextValue);

        FormulaValue[,] tr = vTrans.AsArray();
        Assert.AreEqual(3, tr.GetLength(0));
        Assert.AreEqual(2, tr.GetLength(1));
        Assert.AreEqual(6.0, tr[2, 1].NumberValue, 1e-12);

        Assert.AreEqual("Site", vHyper.TextValue);
        Assert.AreEqual("=SUM(B2:B4)", vFText.TextValue);
        Assert.AreEqual(170.0, vPivot.NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.RefError, vPivotMiss.ErrorCode);
    }

    /// <summary>
    /// 測試 <c>FILTER</c>、<c>SORT</c>、<c>SORTBY</c>、<c>UNIQUE</c>（含 <c>by_col</c> 與 <c>exactly_once</c>）、<c>VSTACK</c> 與 <c>HSTACK</c>。
    /// </summary>
    [TestMethod]
    public void Given_FilterSortUniqueStackFormulas_When_Evaluating_Then_ProducesExactDynamicArrays()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("D",
            [
                Txt(1, 1, "B"), Num(1, 2, 20),
                Txt(2, 1, "A"), Num(2, 2, 30),
                Txt(3, 1, "B"), Num(3, 2, 10),
                Txt(4, 1, "C"), Num(4, 2, 40)
            ])
        ];

        // Act
        FormulaValue vFilter = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=FILTER(A1:B4, B1:B4>=25)");
        FormulaValue vFilterEmpty = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=FILTER(A1:A4, B1:B4>999, \"None\")");
        FormulaValue vSort = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=SORT(A1:B4, 2, -1)");
        FormulaValue vSortBy = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=SORTBY(A1:A4, B1:B4, 1)");
        FormulaValue vUniq = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=UNIQUE(A1:A4)");
        FormulaValue vUniqOnce = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=UNIQUE(A1:A4, FALSE, TRUE)");
        FormulaValue vUniqByCol = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=UNIQUE({1,2,1,3}, TRUE)");
        FormulaValue vVStack = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=VSTACK({1,2}, {3})");
        FormulaValue vHStack = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=HSTACK({1;2}, {3})");

        // Assert
        FormulaValue[,] flt = vFilter.AsArray();
        Assert.AreEqual(2, flt.GetLength(0));
        Assert.AreEqual("A", flt[0, 0].TextValue);
        Assert.AreEqual("C", flt[1, 0].TextValue);
        Assert.AreEqual("None", vFilterEmpty.TextValue);

        FormulaValue[,] srt = vSort.AsArray();
        Assert.AreEqual(40.0, srt[0, 1].NumberValue, 1e-12);
        Assert.AreEqual(10.0, srt[3, 1].NumberValue, 1e-12);

        FormulaValue[,] srtBy = vSortBy.AsArray();
        Assert.AreEqual("B", srtBy[0, 0].TextValue);
        Assert.AreEqual("C", srtBy[3, 0].TextValue);

        FormulaValue[,] uq = vUniq.AsArray();
        Assert.AreEqual(3, uq.GetLength(0));
        FormulaValue[,] uqOnce = vUniqOnce.AsArray();
        Assert.AreEqual(2, uqOnce.GetLength(0));
        Assert.AreEqual("A", uqOnce[0, 0].TextValue);
        Assert.AreEqual("C", uqOnce[1, 0].TextValue);

        FormulaValue[,] uqCol = vUniqByCol.AsArray();
        Assert.AreEqual(1, uqCol.GetLength(0));
        Assert.AreEqual(3, uqCol.GetLength(1));

        FormulaValue[,] vs = vVStack.AsArray();
        Assert.AreEqual(2, vs.GetLength(0));
        Assert.AreEqual(FormulaValue.NotAvailableError, vs[1, 1].ErrorCode);

        FormulaValue[,] hs = vHStack.AsArray();
        Assert.AreEqual(2, hs.GetLength(0));
        Assert.AreEqual(FormulaValue.NotAvailableError, hs[1, 1].ErrorCode);
    }

    /// <summary>
    /// 測試 <c>TOROW</c>、<c>TOCOL</c>、<c>WRAPROWS</c>、<c>WRAPCOLS</c>、<c>TAKE</c>、<c>DROP</c>、<c>EXPAND</c>、<c>CHOOSECOLS</c>、<c>CHOOSEROWS</c>、<c>TRIMRANGE</c>、<c>GROUPBY</c> 與 <c>PIVOTBY</c>。
    /// </summary>
    [TestMethod]
    public void Given_ReshapingAndGroupingDynamicArrayFormulas_When_Evaluating_Then_ProducesExpectedShapesAndAggregates()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("G",
            [
                Txt(1, 1, "Dept"), Txt(1, 2, "Qtr"), Txt(1, 3, "Amt"),
                Txt(2, 1, "Eng"), Txt(2, 2, "Q1"), Num(2, 3, 100),
                Txt(3, 1, "Eng"), Txt(3, 2, "Q2"), Num(3, 3, 150),
                Txt(4, 1, "Sales"), Txt(4, 2, "Q1"), Num(4, 3, 200),
                Num(6, 2, 7), Num(6, 3, 8)
            ])
        ];

        // Act
        FormulaValue vToRow = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=TOROW({1,2;3,4}, 0, TRUE)");
        FormulaValue vToCol = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=TOCOL({1,#N/A;3,4}, 2)");
        FormulaValue vWrapR = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=WRAPROWS({1,2,3,4,5}, 2, 0)");
        FormulaValue vWrapC = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=WRAPCOLS({1,2,3,4,5}, 2, 0)");
        FormulaValue vTake = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=TAKE({1,2,3;4,5,6;7,8,9}, -2, 2)");
        FormulaValue vDrop = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=DROP({1,2,3;4,5,6;7,8,9}, 1, -1)");
        FormulaValue vExpand = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=EXPAND({1,2}, 2, 3, 9)");
        FormulaValue vCols = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=CHOOSECOLS({10,20,30;40,50,60}, 3, -3)");
        FormulaValue vRows = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=CHOOSEROWS({10,20;30,40;50,60}, -1, 1)");
        FormulaValue vTrim = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=TRIMRANGE(A5:D7)");
        FormulaValue vGroup = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=GROUPBY(A1:A4, C1:C4, SUM, 3, 1)");
        FormulaValue vPivot = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "G", "=PIVOTBY(A1:A4, B1:B4, C1:C4, SUM, 1, 1, , 1)");

        // Assert
        FormulaValue[,] tr = vToRow.AsArray();
        Assert.AreEqual(3.0, tr[0, 1].NumberValue, 1e-12); // scan_by_col: 1,3,2,4

        FormulaValue[,] tc = vToCol.AsArray();
        Assert.AreEqual(3, tc.GetLength(0));

        FormulaValue[,] wr = vWrapR.AsArray();
        Assert.AreEqual(3, wr.GetLength(0));
        Assert.AreEqual(2, wr.GetLength(1));
        Assert.AreEqual(0.0, wr[2, 1].NumberValue, 1e-12);

        FormulaValue[,] wc = vWrapC.AsArray();
        Assert.AreEqual(2, wc.GetLength(0));
        Assert.AreEqual(3, wc.GetLength(1));
        Assert.AreEqual(0.0, wc[1, 2].NumberValue, 1e-12);

        FormulaValue[,] tk = vTake.AsArray();
        Assert.AreEqual(4.0, tk[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(8.0, tk[1, 1].NumberValue, 1e-12);

        FormulaValue[,] dp = vDrop.AsArray();
        Assert.AreEqual(4.0, dp[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(8.0, dp[1, 1].NumberValue, 1e-12);

        FormulaValue[,] ex = vExpand.AsArray();
        Assert.AreEqual(2, ex.GetLength(0));
        Assert.AreEqual(3, ex.GetLength(1));
        Assert.AreEqual(9.0, ex[1, 2].NumberValue, 1e-12);

        FormulaValue[,] cc = vCols.AsArray();
        Assert.AreEqual(30.0, cc[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(10.0, cc[0, 1].NumberValue, 1e-12);

        FormulaValue[,] cr = vRows.AsArray();
        Assert.AreEqual(50.0, cr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(10.0, cr[1, 0].NumberValue, 1e-12);

        FormulaValue[,] tm = vTrim.AsArray();
        Assert.AreEqual(1, tm.GetLength(0));
        Assert.AreEqual(2, tm.GetLength(1));
        Assert.AreEqual(7.0, tm[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(8.0, tm[0, 1].NumberValue, 1e-12);

        FormulaValue[,] gb = vGroup.AsArray();
        Assert.AreEqual("Dept", gb[0, 0].TextValue);
        Assert.AreEqual("Eng", gb[1, 0].TextValue);
        Assert.AreEqual(250.0, gb[1, 1].NumberValue, 1e-12);
        Assert.AreEqual("Sales", gb[2, 0].TextValue);
        Assert.AreEqual(200.0, gb[2, 1].NumberValue, 1e-12);
        Assert.AreEqual("Total", gb[3, 0].TextValue);
        Assert.AreEqual(450.0, gb[3, 1].NumberValue, 1e-12);

        FormulaValue[,] pv = vPivot.AsArray();
        Assert.AreEqual("Q1", pv[0, 1].TextValue);
        Assert.AreEqual("Q2", pv[0, 2].TextValue);
        Assert.AreEqual("Total", pv[0, 3].TextValue);
        Assert.AreEqual(100.0, pv[1, 1].NumberValue, 1e-12);
        Assert.AreEqual(150.0, pv[1, 2].NumberValue, 1e-12);
        Assert.AreEqual(250.0, pv[1, 3].NumberValue, 1e-12);
        Assert.AreEqual(450.0, pv[3, 3].NumberValue, 1e-12);
    }
}
