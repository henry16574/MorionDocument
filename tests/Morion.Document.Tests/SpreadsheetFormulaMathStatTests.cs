using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> 數學、三角、矩陣、動態數列、統計、迴歸與指數平滑（ETS）公式函式。
/// 全部測試皆為 100% 決定性離線驗證（使用固定 <see cref="FormulaEvaluationOptions.RandomSeed"/>）。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaMathStatTests
{
    private static readonly IReadOnlyList<InMemoryWorksheet> EmptySheets =
    [
        new("Sheet1", Array.Empty<InMemorySpreadsheetCell>())
    ];

    private static FormulaValue Eval(string formula, FormulaEvaluationOptions? options = null) =>
        SpreadsheetFormulaEvaluator.EvaluateFormula(EmptySheets, "Sheet1", formula, options);

    /// <summary>
    /// 測試算術、進位/捨去、次方與對數函式之標準計算與邊界錯誤處理。
    /// </summary>
    [TestMethod]
    public void Given_ArithmeticRoundingPowerAndLogFormulas_When_Evaluating_Then_ReturnsExactExcelValues()
    {
        // Arrange
        const string fModNeg = "=MOD(-3, 2)";
        const string fModNegDiv = "=MOD(3, -2)";
        const string fInt = "=INT(-8.9)";
        const string fTrunc = "=TRUNC(-8.956, 1)";
        const string fQuotient = "=QUOTIENT(-5, 2)";
        const string fMRound = "=MROUND(10, 3)";
        const string fCeilNeg = "=CEILING(-2.5, -2)";
        const string fCeilPrecise = "=CEILING.PRECISE(-4.3, 2)";
        const string fCeilMathMode = "=CEILING.MATH(-5.5, 2, 1)";
        const string fFloor = "=FLOOR(3.7, 2)";
        const string fFloorPrecise = "=FLOOR.PRECISE(-4.3, 2)";
        const string fFloorMathMode = "=FLOOR.MATH(-5.5, 2, 1)";
        const string fEven = "=EVEN(-1.1)";
        const string fOdd = "=ODD(2)";
        const string fSqrtPi = "=SQRTPI(4)";
        const string fLog = "=LOG(8, 2)";
        const string fLog10 = "=LOG10(1000)";
        const string fPowerZero = "=POWER(0, 0)";

        // Act
        FormulaValue rModNeg = Eval(fModNeg);
        FormulaValue rModNegDiv = Eval(fModNegDiv);
        FormulaValue rInt = Eval(fInt);
        FormulaValue rTrunc = Eval(fTrunc);
        FormulaValue rQuotient = Eval(fQuotient);
        FormulaValue rMRound = Eval(fMRound);
        FormulaValue rCeilNeg = Eval(fCeilNeg);
        FormulaValue rCeilPrecise = Eval(fCeilPrecise);
        FormulaValue rCeilMathMode = Eval(fCeilMathMode);
        FormulaValue rFloor = Eval(fFloor);
        FormulaValue rFloorPrecise = Eval(fFloorPrecise);
        FormulaValue rFloorMathMode = Eval(fFloorMathMode);
        FormulaValue rEven = Eval(fEven);
        FormulaValue rOdd = Eval(fOdd);
        FormulaValue rSqrtPi = Eval(fSqrtPi);
        FormulaValue rLog = Eval(fLog);
        FormulaValue rLog10 = Eval(fLog10);
        FormulaValue rPowerZero = Eval(fPowerZero);

        // Assert
        Assert.AreEqual(1.0, rModNeg.NumberValue, 1e-12);
        Assert.AreEqual(-1.0, rModNegDiv.NumberValue, 1e-12);
        Assert.AreEqual(-9.0, rInt.NumberValue, 1e-12);
        Assert.AreEqual(-8.9, rTrunc.NumberValue, 1e-12);
        Assert.AreEqual(-2.0, rQuotient.NumberValue, 1e-12);
        Assert.AreEqual(9.0, rMRound.NumberValue, 1e-12);
        Assert.AreEqual(-4.0, rCeilNeg.NumberValue, 1e-12);
        Assert.AreEqual(-4.0, rCeilPrecise.NumberValue, 1e-12);
        Assert.AreEqual(-6.0, rCeilMathMode.NumberValue, 1e-12);
        Assert.AreEqual(2.0, rFloor.NumberValue, 1e-12);
        Assert.AreEqual(-6.0, rFloorPrecise.NumberValue, 1e-12);
        Assert.AreEqual(-4.0, rFloorMathMode.NumberValue, 1e-12);
        Assert.AreEqual(-2.0, rEven.NumberValue, 1e-12);
        Assert.AreEqual(3.0, rOdd.NumberValue, 1e-12);
        Assert.AreEqual(Math.Sqrt(4.0 * Math.PI), rSqrtPi.NumberValue, 1e-12);
        Assert.AreEqual(3.0, rLog.NumberValue, 1e-12);
        Assert.AreEqual(3.0, rLog10.NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.NumError, rPowerZero.ErrorCode);
    }

    /// <summary>
    /// 測試組合數學、數論、冪級數與羅馬／進位制轉換函式。
    /// </summary>
    [TestMethod]
    public void Given_CombinatoricsSeriesAndNumeralFormulas_When_Evaluating_Then_ReturnsExactValues()
    {
        // Arrange
        FormulaValue fact = Eval("=FACT(5)");
        // Act
        FormulaValue factD = Eval("=FACTDOUBLE(7)");
        FormulaValue combin = Eval("=COMBIN(8, 2)");
        FormulaValue combinA = Eval("=COMBINA(4, 3)");
        FormulaValue permut = Eval("=PERMUT(5, 2)");
        FormulaValue permutA = Eval("=PERMUTATIONA(3, 2)");
        FormulaValue gcd = Eval("=GCD(24, 36, 60)");
        FormulaValue lcm = Eval("=LCM(4, 6, 10)");
        FormulaValue multi = Eval("=MULTINOMIAL(2, 3, 4)");
        FormulaValue series = Eval("=SERIESSUM(2, 1, 2, {1, 2, 3})");
        FormulaValue romanClassic = Eval("=ROMAN(499, 0)");
        FormulaValue romanConcise = Eval("=ROMAN(499, 4)");
        FormulaValue arabicPos = Eval("=ARABIC(\"MCMXCIX\")");
        FormulaValue arabicNeg = Eval("=ARABIC(\"-XIV\")");
        FormulaValue baseHex = Eval("=BASE(255, 16, 4)");
        FormulaValue decHex = Eval("=DECIMAL(\"FF\", 16)");

        // Assert
        Assert.AreEqual(120.0, fact.NumberValue, 1e-12);
        Assert.AreEqual(105.0, factD.NumberValue, 1e-12);
        Assert.AreEqual(28.0, combin.NumberValue, 1e-12);
        Assert.AreEqual(20.0, combinA.NumberValue, 1e-12);
        Assert.AreEqual(20.0, permut.NumberValue, 1e-12);
        Assert.AreEqual(9.0, permutA.NumberValue, 1e-12);
        Assert.AreEqual(12.0, gcd.NumberValue, 1e-12);
        Assert.AreEqual(60.0, lcm.NumberValue, 1e-12);
        Assert.AreEqual(1260.0, multi.NumberValue, 1e-12);
        Assert.AreEqual(114.0, series.NumberValue, 1e-12);
        Assert.AreEqual("CDXCIX", romanClassic.TextValue);
        Assert.AreEqual("ID", romanConcise.TextValue);
        Assert.AreEqual(1999.0, arabicPos.NumberValue, 1e-12);
        Assert.AreEqual(-14.0, arabicNeg.NumberValue, 1e-12);
        Assert.AreEqual("00FF", baseHex.TextValue);
        Assert.AreEqual(255.0, decHex.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試 <c>PRODUCT</c>、<c>SUMIFS</c>、<c>SUMPRODUCT</c>、<c>SUMSQ</c>、<c>SUMX*</c>、<c>SUBTOTAL</c> 與忽略錯誤之 <c>AGGREGATE</c>。
    /// </summary>
    [TestMethod]
    public void Given_ConditionalSumsProductsAndAggregateFormulas_When_Evaluating_Then_ComputesAccurateResults()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Data",
            [
                new(1, 1, SpreadsheetReadValueType.Text, "A"),
                new(2, 1, SpreadsheetReadValueType.Text, "B"),
                new(3, 1, SpreadsheetReadValueType.Text, "A"),
                new(4, 1, SpreadsheetReadValueType.Text, "A"),
                new(1, 2, SpreadsheetReadValueType.Number, "10", NumericValue: 10),
                new(2, 2, SpreadsheetReadValueType.Number, "20", NumericValue: 20),
                new(3, 2, SpreadsheetReadValueType.Number, "30", NumericValue: 30),
                new(4, 2, SpreadsheetReadValueType.Number, "5", NumericValue: 5),
                new(1, 3, SpreadsheetReadValueType.Number, "10", NumericValue: 10),
                new(2, 3, SpreadsheetReadValueType.Error, "#DIV/0!"),
                new(3, 3, SpreadsheetReadValueType.Number, "40", NumericValue: 40),
                new(4, 3, SpreadsheetReadValueType.Number, "20", NumericValue: 20)
            ])
        ];

        // Act
        FormulaValue sumIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Data", "=SUMIFS(B1:B4, A1:A4, \"A\", B1:B4, \">=10\")");
        FormulaValue sumProd = Eval("=SUMPRODUCT({1,2,3}, {4,5,6})");
        FormulaValue sumSq = Eval("=SUMSQ(3, 4)");
        FormulaValue sumX2MY2 = Eval("=SUMX2MY2({2,3}, {1,2})");
        FormulaValue sumX2PY2 = Eval("=SUMX2PY2({2,3}, {1,2})");
        FormulaValue sumXMY2 = Eval("=SUMXMY2({2,5}, {1,2})");
        FormulaValue prod = Eval("=PRODUCT(2, 3, 4)");
        FormulaValue subtotal = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Data", "=SUBTOTAL(9, B1:B4)");
        FormulaValue aggIgnoreErr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Data", "=AGGREGATE(9, 6, C1:C4)");
        FormulaValue aggLargeIgnoreErr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Data", "=AGGREGATE(14, 6, C1:C4, 2)");

        // Assert
        Assert.AreEqual(40.0, sumIfs.NumberValue, 1e-12);
        Assert.AreEqual(32.0, sumProd.NumberValue, 1e-12);
        Assert.AreEqual(25.0, sumSq.NumberValue, 1e-12);
        Assert.AreEqual(8.0, sumX2MY2.NumberValue, 1e-12);
        Assert.AreEqual(18.0, sumX2PY2.NumberValue, 1e-12);
        Assert.AreEqual(10.0, sumXMY2.NumberValue, 1e-12);
        Assert.AreEqual(24.0, prod.NumberValue, 1e-12);
        Assert.AreEqual(65.0, subtotal.NumberValue, 1e-12);
        Assert.AreEqual(70.0, aggIgnoreErr.NumberValue, 1e-12);
        Assert.AreEqual(20.0, aggLargeIgnoreErr.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試全部 24 個三角與雙曲函式，包含 Excel 特有之 <c>ATAN2(x, y)</c> 參數順序與 <c>ACOT</c> 主值區間 <c>(0, π)</c>。
    /// </summary>
    [TestMethod]
    public void Given_TrigonometricAndHyperbolicFormulas_When_Evaluating_Then_MatchesExcelIdentities()
    {
        // Arrange
        FormulaValue deg = Eval("=DEGREES(PI())");
        // Act
        FormulaValue rad = Eval("=RADIANS(180)");
        FormulaValue sin = Eval("=SIN(PI()/6)");
        FormulaValue cos = Eval("=COS(PI()/3)");
        FormulaValue tan = Eval("=TAN(PI()/4)");
        FormulaValue asin = Eval("=ASIN(0.5)");
        FormulaValue acos = Eval("=ACOS(0.5)");
        FormulaValue atan = Eval("=ATAN(1)");
        FormulaValue atan2 = Eval("=ATAN2(-1, 0)");
        FormulaValue atan2Zero = Eval("=ATAN2(0, 0)");
        FormulaValue sec = Eval("=SEC(0)");
        FormulaValue csc = Eval("=CSC(PI()/2)");
        FormulaValue cot = Eval("=COT(PI()/4)");
        FormulaValue acotNeg = Eval("=ACOT(-1)");
        FormulaValue acoth = Eval("=ACOTH(2)");
        FormulaValue sinh = Eval("=SINH(0)");
        FormulaValue cosh = Eval("=COSH(0)");
        FormulaValue tanh = Eval("=TANH(0)");
        FormulaValue asinh = Eval("=ASINH(SINH(1.2))");
        FormulaValue acosh = Eval("=ACOSH(COSH(1.5))");
        FormulaValue atanh = Eval("=ATANH(TANH(0.7))");
        FormulaValue sech = Eval("=SECH(0)");
        FormulaValue csch = Eval("=CSCH(1)");
        FormulaValue coth = Eval("=COTH(1)");

        // Assert
        Assert.AreEqual(180.0, deg.NumberValue, 1e-12);
        Assert.AreEqual(Math.PI, rad.NumberValue, 1e-12);
        Assert.AreEqual(0.5, sin.NumberValue, 1e-12);
        Assert.AreEqual(0.5, cos.NumberValue, 1e-12);
        Assert.AreEqual(1.0, tan.NumberValue, 1e-12);
        Assert.AreEqual(Math.PI / 6.0, asin.NumberValue, 1e-12);
        Assert.AreEqual(Math.PI / 3.0, acos.NumberValue, 1e-12);
        Assert.AreEqual(Math.PI / 4.0, atan.NumberValue, 1e-12);
        Assert.AreEqual(Math.PI, atan2.NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.DivZeroError, atan2Zero.ErrorCode);
        Assert.AreEqual(1.0, sec.NumberValue, 1e-12);
        Assert.AreEqual(1.0, csc.NumberValue, 1e-12);
        Assert.AreEqual(1.0, cot.NumberValue, 1e-12);
        Assert.AreEqual(3.0 * Math.PI / 4.0, acotNeg.NumberValue, 1e-12);
        Assert.AreEqual(0.5 * Math.Log(3.0), acoth.NumberValue, 1e-12);
        Assert.AreEqual(0.0, sinh.NumberValue, 1e-12);
        Assert.AreEqual(1.0, cosh.NumberValue, 1e-12);
        Assert.AreEqual(0.0, tanh.NumberValue, 1e-12);
        Assert.AreEqual(1.2, asinh.NumberValue, 1e-12);
        Assert.AreEqual(1.5, acosh.NumberValue, 1e-12);
        Assert.AreEqual(0.7, atanh.NumberValue, 1e-12);
        Assert.AreEqual(1.0, sech.NumberValue, 1e-12);
        Assert.AreEqual(1.0 / Math.Sinh(1.0), csch.NumberValue, 1e-12);
        Assert.AreEqual(Math.Cosh(1.0) / Math.Sinh(1.0), coth.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試矩陣代數 (<c>MDETERM</c>、<c>MINVERSE</c>、<c>MMULT</c>、<c>MUNIT</c>)、<c>SEQUENCE</c> 與固定種子之 <c>RAND*</c>。
    /// </summary>
    [TestMethod]
    public void Given_MatrixSequenceAndSeededRandomFormulas_When_Evaluating_Then_ProducesExactAndDeterministicResults()
    {
        // Arrange
        var seedOpts = new FormulaEvaluationOptions(RandomSeed: 20260701UL);

        // Act
        FormulaValue det = Eval("=MDETERM({1,2;3,4})");
        FormulaValue inv = Eval("=MINVERSE({4,7;2,6})");
        FormulaValue prod = Eval("=MMULT({1,2;3,4}, {5,6;7,8})");
        FormulaValue identity = Eval("=MUNIT(2)");
        FormulaValue seq = Eval("=SEQUENCE(2, 3, 10, 5)");
        FormulaValue r1 = Eval("=RAND()", seedOpts);
        FormulaValue r2 = Eval("=RAND()", seedOpts);
        FormulaValue rb1 = Eval("=RANDBETWEEN(10, 20)", seedOpts);
        FormulaValue rb2 = Eval("=RANDBETWEEN(10, 20)", seedOpts);
        FormulaValue ra1 = Eval("=RANDARRAY(2, 2, 1, 10, TRUE)", seedOpts);
        FormulaValue ra2 = Eval("=RANDARRAY(2, 2, 1, 10, TRUE)", seedOpts);

        // Assert
        Assert.AreEqual(-2.0, det.NumberValue, 1e-12);
        FormulaValue[,] invArr = inv.AsArray();
        Assert.AreEqual(0.6, invArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(-0.7, invArr[0, 1].NumberValue, 1e-12);
        Assert.AreEqual(-0.2, invArr[1, 0].NumberValue, 1e-12);
        Assert.AreEqual(0.4, invArr[1, 1].NumberValue, 1e-12);

        FormulaValue[,] prodArr = prod.AsArray();
        Assert.AreEqual(19.0, prodArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(50.0, prodArr[1, 1].NumberValue, 1e-12);

        FormulaValue[,] idArr = identity.AsArray();
        Assert.AreEqual(1.0, idArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(0.0, idArr[0, 1].NumberValue, 1e-12);

        FormulaValue[,] seqArr = seq.AsArray();
        Assert.AreEqual(10.0, seqArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(35.0, seqArr[1, 2].NumberValue, 1e-12);

        Assert.AreEqual(r1.NumberValue, r2.NumberValue, 1e-15);
        Assert.IsTrue(r1.NumberValue is >= 0.0 and < 1.0);
        Assert.AreEqual(rb1.NumberValue, rb2.NumberValue, 1e-15);
        Assert.IsTrue(rb1.NumberValue is >= 10.0 and <= 20.0);
        Assert.AreEqual(ra1, ra2);
        Assert.AreEqual(2, ra1.RowCount);
        Assert.AreEqual(2, ra1.ColumnCount);
    }

    /// <summary>
    /// 測試敘述統計、條件統計、分位數、排名、<c>FREQUENCY</c> 與 <c>PROB</c> 函式。
    /// </summary>
    [TestMethod]
    public void Given_DescriptiveConditionalAndQuantileStatFormulas_When_Evaluating_Then_MatchesExcelResults()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Stats",
            [
                new(1, 1, SpreadsheetReadValueType.Text, "X"),
                new(2, 1, SpreadsheetReadValueType.Text, "X"),
                new(3, 1, SpreadsheetReadValueType.Text, "Y"),
                new(4, 1, SpreadsheetReadValueType.Empty, null),
                new(1, 2, SpreadsheetReadValueType.Number, "10", NumericValue: 10),
                new(2, 2, SpreadsheetReadValueType.Number, "30", NumericValue: 30),
                new(3, 2, SpreadsheetReadValueType.Number, "20", NumericValue: 20),
                new(4, 2, SpreadsheetReadValueType.Boolean, "TRUE", BoolValue: true)
            ])
        ];

        // Act
        FormulaValue avgA = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Stats", "=AVERAGEA(B1:B4)");
        FormulaValue avgIf = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Stats", "=AVERAGEIF(A1:A3, \"X\", B1:B3)");
        FormulaValue avgIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Stats", "=AVERAGEIFS(B1:B3, A1:A3, \"X\", B1:B3, \">5\")");
        FormulaValue maxIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Stats", "=MAXIFS(B1:B3, A1:A3, \"X\")");
        FormulaValue minIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Stats", "=MINIFS(B1:B3, A1:A3, \"X\")");
        FormulaValue countBlank = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Stats", "=COUNTBLANK(A1:A4)");
        FormulaValue countIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Stats", "=COUNTIFS(A1:A3, \"X\", B1:B3, \">=10\")");
        FormulaValue median = Eval("=MEDIAN(1, 2, 3, 10)");
        FormulaValue modeSngl = Eval("=MODE.SNGL(5, 2, 5, 3, 2)");
        FormulaValue modeMult = Eval("=MODE.MULT(5, 2, 5, 3, 2)");
        FormulaValue geoMean = Eval("=GEOMEAN(4, 9)");
        FormulaValue harMean = Eval("=HARMEAN(2, 6)");
        FormulaValue trimMean = Eval("=TRIMMEAN({1, 2, 3, 4, 5, 100}, 0.4)");
        FormulaValue aveDev = Eval("=AVEDEV(2, 4, 6, 8)");
        FormulaValue devSq = Eval("=DEVSQ(2, 4, 6, 8)");
        FormulaValue pctOf = Eval("=PERCENTOF({2, 3}, {2, 3, 5, 10})");
        FormulaValue stdevS = Eval("=STDEV.S(2, 4, 4, 4, 5, 5, 7, 9)");
        FormulaValue stdevP = Eval("=STDEV.P(2, 4, 4, 4, 5, 5, 7, 9)");
        FormulaValue varS = Eval("=VAR.S(2, 4, 6)");
        FormulaValue varP = Eval("=VAR.P(2, 4, 6)");
        FormulaValue skew = Eval("=SKEW(3, 4, 5, 2, 3, 4, 5, 6, 4, 7)");
        FormulaValue kurt = Eval("=KURT(3, 4, 5, 2, 3, 4, 5, 6, 4, 7)");
        FormulaValue stdz = Eval("=STANDARDIZE(42, 40, 1.5)");
        FormulaValue large = Eval("=LARGE({10, 50, 30, 40}, 2)");
        FormulaValue small = Eval("=SMALL({10, 50, 30, 40}, 2)");
        FormulaValue rankEq = Eval("=RANK.EQ(20, {10, 20, 20, 30})");
        FormulaValue rankAvg = Eval("=RANK.AVG(20, {10, 20, 20, 30})");
        FormulaValue pctInc = Eval("=PERCENTILE.INC({1, 2, 3, 4}, 0.25)");
        FormulaValue pctExc = Eval("=PERCENTILE.EXC({1, 2, 3, 4}, 0.25)");
        FormulaValue quartInc = Eval("=QUARTILE.INC({1, 2, 3, 4}, 3)");
        FormulaValue pctRank = Eval("=PERCENTRANK.INC({1, 2, 3, 4, 5}, 3)");
        FormulaValue freq = Eval("=FREQUENCY({5, 12, 18, 25, 31}, {10, 20, 30})");
        FormulaValue prob = Eval("=PROB({0, 1, 2, 3}, {0.2, 0.3, 0.1, 0.4}, 1, 2)");

        // Assert
        Assert.AreEqual(15.25, avgA.NumberValue, 1e-12);
        Assert.AreEqual(20.0, avgIf.NumberValue, 1e-12);
        Assert.AreEqual(20.0, avgIfs.NumberValue, 1e-12);
        Assert.AreEqual(30.0, maxIfs.NumberValue, 1e-12);
        Assert.AreEqual(10.0, minIfs.NumberValue, 1e-12);
        Assert.AreEqual(1.0, countBlank.NumberValue, 1e-12);
        Assert.AreEqual(2.0, countIfs.NumberValue, 1e-12);
        Assert.AreEqual(2.5, median.NumberValue, 1e-12);
        Assert.AreEqual(5.0, modeSngl.NumberValue, 1e-12);
        Assert.AreEqual(2, modeMult.RowCount);
        Assert.AreEqual(6.0, geoMean.NumberValue, 1e-12);
        Assert.AreEqual(3.0, harMean.NumberValue, 1e-12);
        Assert.AreEqual(3.5, trimMean.NumberValue, 1e-12);
        Assert.AreEqual(2.0, aveDev.NumberValue, 1e-12);
        Assert.AreEqual(20.0, devSq.NumberValue, 1e-12);
        Assert.AreEqual(0.25, pctOf.NumberValue, 1e-12);
        Assert.AreEqual(Math.Sqrt(32.0 / 7.0), stdevS.NumberValue, 1e-12);
        Assert.AreEqual(2.0, stdevP.NumberValue, 1e-12);
        Assert.AreEqual(4.0, varS.NumberValue, 1e-12);
        Assert.AreEqual(8.0 / 3.0, varP.NumberValue, 1e-12);
        Assert.AreEqual(0.3595430714067974, skew.NumberValue, 1e-9);
        Assert.AreEqual(-0.15179963720841627, kurt.NumberValue, 1e-9);
        Assert.AreEqual(4.0 / 3.0, stdz.NumberValue, 1e-12);
        Assert.AreEqual(40.0, large.NumberValue, 1e-12);
        Assert.AreEqual(30.0, small.NumberValue, 1e-12);
        Assert.AreEqual(2.0, rankEq.NumberValue, 1e-12);
        Assert.AreEqual(2.5, rankAvg.NumberValue, 1e-12);
        Assert.AreEqual(1.75, pctInc.NumberValue, 1e-12);
        Assert.AreEqual(1.25, pctExc.NumberValue, 1e-12);
        Assert.AreEqual(3.25, quartInc.NumberValue, 1e-12);
        Assert.AreEqual(0.5, pctRank.NumberValue, 1e-12);

        FormulaValue[,] freqArr = freq.AsArray();
        Assert.AreEqual(4, freqArr.GetLength(0));
        Assert.AreEqual(1.0, freqArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(2.0, freqArr[1, 0].NumberValue, 1e-12);
        Assert.AreEqual(1.0, freqArr[2, 0].NumberValue, 1e-12);
        Assert.AreEqual(1.0, freqArr[3, 0].NumberValue, 1e-12);
        Assert.AreEqual(0.4, prob.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試相關係數、共變異數、線性與指數迴歸 (<c>LINEST</c>、<c>LOGEST</c>、<c>TREND</c>、<c>GROWTH</c>)、Fisher 轉換與 <c>FORECAST.ETS*</c>。
    /// </summary>
    [TestMethod]
    public void Given_RegressionFisherAndEtsFormulas_When_Evaluating_Then_ReturnsAccurateFitAndForecasts()
    {
        // Arrange
        FormulaValue correl = Eval("=CORREL({1,2,3,4}, {2,4,6,8})");
        // Act
        FormulaValue covP = Eval("=COVARIANCE.P({1,2,3}, {2,4,6})");
        FormulaValue covS = Eval("=COVARIANCE.S({1,2,3}, {2,4,6})");
        FormulaValue slope = Eval("=SLOPE({5,7,9,11}, {1,2,3,4})");
        FormulaValue intercept = Eval("=INTERCEPT({5,7,9,11}, {1,2,3,4})");
        FormulaValue rsq = Eval("=RSQ({5,7,9,11}, {1,2,3,4})");
        FormulaValue steyx = Eval("=STEYX({2,4,5,8}, {1,2,3,4})");
        FormulaValue forecast = Eval("=FORECAST.LINEAR(5, {5,7,9,11}, {1,2,3,4})");
        FormulaValue linestStats = Eval("=LINEST({2;4;5;8}, {1;2;3;4}, TRUE, TRUE)");
        FormulaValue linestMulti = Eval("=LINEST({10;15;21;28}, {1,2;2,3;3,5;4,7})");
        FormulaValue logest = Eval("=LOGEST({6,12,24,48}, {1,2,3,4})");
        FormulaValue trend = Eval("=TREND({5,7,9,11}, {1,2,3,4}, {5,6})");
        FormulaValue growth = Eval("=GROWTH({6,12,24,48}, {1,2,3,4}, 5)");
        FormulaValue fisherRound = Eval("=FISHERINV(FISHER(0.6))");

        // Seasonal series with period 4: 100 + 2*t + seasonal(10, -10, 5, -5)
        const string etsVals = "{110,92,109,101,118,100,117,109,126,108,125,117}";
        const string etsTime = "{1,2,3,4,5,6,7,8,9,10,11,12}";
        FormulaValue etsSeason = Eval($"=FORECAST.ETS.SEASONALITY({etsVals}, {etsTime})");
        FormulaValue etsPred = Eval($"=FORECAST.ETS(13, {etsVals}, {etsTime}, 4)");
        FormulaValue etsConf = Eval($"=FORECAST.ETS.CONFINT(13, {etsVals}, {etsTime}, 0.95, 4)");
        FormulaValue etsStep = Eval($"=FORECAST.ETS.STAT({etsVals}, {etsTime}, 8, 4)");

        // Assert
        Assert.AreEqual(1.0, correl.NumberValue, 1e-12);
        Assert.AreEqual(4.0 / 3.0, covP.NumberValue, 1e-12);
        Assert.AreEqual(2.0, covS.NumberValue, 1e-12);
        Assert.AreEqual(2.0, slope.NumberValue, 1e-12);
        Assert.AreEqual(3.0, intercept.NumberValue, 1e-12);
        Assert.AreEqual(1.0, rsq.NumberValue, 1e-12);
        Assert.AreEqual(Math.Sqrt(0.35), steyx.NumberValue, 1e-9);
        Assert.AreEqual(13.0, forecast.NumberValue, 1e-12);

        FormulaValue[,] lsArr = linestStats.AsArray();
        Assert.AreEqual(5, lsArr.GetLength(0));
        Assert.AreEqual(1.9, lsArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(0.0, lsArr[0, 1].NumberValue, 1e-12);
        Assert.AreEqual(2.0, lsArr[3, 1].NumberValue, 1e-12); // df = 4 - 2 = 2

        FormulaValue[,] lmArr = linestMulti.AsArray();
        Assert.AreEqual(3, lmArr.GetLength(1));

        FormulaValue[,] logArr = logest.AsArray();
        Assert.AreEqual(2.0, logArr[0, 0].NumberValue, 1e-10);
        Assert.AreEqual(3.0, logArr[0, 1].NumberValue, 1e-10);

        FormulaValue[,] trendArr = trend.AsArray();
        Assert.AreEqual(13.0, trendArr[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(15.0, trendArr[0, 1].NumberValue, 1e-12);
        Assert.AreEqual(96.0, growth.NumberValue, 1e-9);
        Assert.AreEqual(0.6, fisherRound.NumberValue, 1e-12);

        Assert.AreEqual(4.0, etsSeason.NumberValue, 1e-9);
        Assert.AreEqual(134.0, etsPred.NumberValue, 1.0);
        Assert.IsTrue(etsConf.NumberValue >= 0.0);
        Assert.AreEqual(1.0, etsStep.NumberValue, 1e-12);
    }
}
