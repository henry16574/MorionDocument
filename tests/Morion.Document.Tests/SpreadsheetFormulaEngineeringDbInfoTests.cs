using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> Wave 2C 資訊函數、離線外部函數存根（永不回傳 <c>#NAME?</c>）、
/// 工程進位／位元／誤差／複數／貝索／單位換算 (<c>CONVERT</c>) 以及 12 個資料庫函數 (<c>DSUM</c>..<c>DVARP</c>)。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaEngineeringDbInfoTests
{
    private static InMemorySpreadsheetCell Num(int r, int c, double v) =>
        new(r, c, SpreadsheetReadValueType.Number, v.ToString(CultureInfo.InvariantCulture), NumericValue: v);

    private static InMemorySpreadsheetCell Txt(int r, int c, string s) =>
        new(r, c, SpreadsheetReadValueType.Text, s);

    private static InMemorySpreadsheetCell BoolCell(int r, int c, bool b) =>
        new(r, c, SpreadsheetReadValueType.Boolean, b ? "TRUE" : "FALSE", BoolValue: b);

    private static InMemorySpreadsheetCell FormulaCell(int r, int c, string f) =>
        new(r, c, SpreadsheetReadValueType.Empty, null, Formula: f);

    /// <summary>
    /// 測試資訊函數 <c>ISBLANK</c>..<c>ISTEXT</c>、<c>ISFORMULA</c>、<c>ISREF</c>、<c>TYPE</c>（含 128 Lambda）、<c>NA</c>、<c>SHEET</c>、<c>SHEETS</c>、<c>CELL</c> 與 <c>INFO</c>。
    /// </summary>
    [TestMethod]
    public void Given_InformationFormulas_When_Evaluating_Then_ReturnsExactMetadataAndTypeCodes()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("S1", [Num(1, 1, 42), Txt(1, 2, "hi"), BoolCell(1, 3, true), FormulaCell(1, 4, "=A1*2")]),
            new("S2", [Num(1, 1, 7)]),
            new("S3", [Num(1, 1, 9)])
        ];

        // Act
        FormulaValue vBlank = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISBLANK(A2)");
        FormulaValue vEmptyStrBlank = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISBLANK(\"\")");
        FormulaValue vErr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISERR(#N/A)");
        FormulaValue vError = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISERROR(#N/A)");
        FormulaValue vEven = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISEVEN(4.9)");
        FormulaValue vOdd = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISODD(3.7)");
        FormulaValue vIsFormula = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISFORMULA(D1)");
        FormulaValue vIsRefTrue = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISREF(A1:B2)");
        FormulaValue vIsRefFalse = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ISREF(123)");
        FormulaValue vTypeNum = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=TYPE(1)");
        FormulaValue vTypeTxt = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=TYPE(\"a\")");
        FormulaValue vTypeBool = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=TYPE(TRUE)");
        FormulaValue vTypeErr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=TYPE(NA())");
        FormulaValue vTypeArr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=TYPE({1,2})");
        FormulaValue vTypeLam = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=TYPE(LAMBDA(x,x))");
        FormulaValue vSheet = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=SHEET(S2!A1)");
        FormulaValue vSheets = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=SHEETS(S1:S3!A1)");
        FormulaValue vCellAddr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=CELL(\"address\", B1)");
        FormulaValue vInfoRecalc = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=INFO(\"recalc\")");

        // Assert
        Assert.AreEqual(FormulaValue.FromBoolean(true), vBlank);
        Assert.AreEqual(FormulaValue.FromBoolean(false), vEmptyStrBlank);
        Assert.AreEqual(FormulaValue.FromBoolean(false), vErr);
        Assert.AreEqual(FormulaValue.FromBoolean(true), vError);
        Assert.AreEqual(FormulaValue.FromBoolean(true), vEven);
        Assert.AreEqual(FormulaValue.FromBoolean(true), vOdd);
        Assert.AreEqual(FormulaValue.FromBoolean(true), vIsFormula);
        Assert.AreEqual(FormulaValue.FromBoolean(true), vIsRefTrue);
        Assert.AreEqual(FormulaValue.FromBoolean(false), vIsRefFalse);
        Assert.AreEqual(1.0, vTypeNum.NumberValue, 1e-12);
        Assert.AreEqual(2.0, vTypeTxt.NumberValue, 1e-12);
        Assert.AreEqual(4.0, vTypeBool.NumberValue, 1e-12);
        Assert.AreEqual(16.0, vTypeErr.NumberValue, 1e-12);
        Assert.AreEqual(64.0, vTypeArr.NumberValue, 1e-12);
        Assert.AreEqual(128.0, vTypeLam.NumberValue, 1e-12);
        Assert.AreEqual(2.0, vSheet.NumberValue, 1e-12);
        Assert.AreEqual(3.0, vSheets.NumberValue, 1e-12);
        Assert.AreEqual("$B$1", vCellAddr.TextValue);
        Assert.AreEqual("Automatic", vInfoRecalc.TextValue);
    }

    /// <summary>
    /// 測試 <c>ERROR.TYPE</c> 對全部 14 種標準 Excel 錯誤碼回傳正確代碼 1..14。
    /// </summary>
    [TestMethod]
    [DataRow("#NULL!", 1.0)]
    [DataRow("#DIV/0!", 2.0)]
    [DataRow("#VALUE!", 3.0)]
    [DataRow("#REF!", 4.0)]
    [DataRow("#NAME?", 5.0)]
    [DataRow("#NUM!", 6.0)]
    [DataRow("#N/A", 7.0)]
    [DataRow("#GETTING_DATA", 8.0)]
    [DataRow("#SPILL!", 9.0)]
    [DataRow("#CONNECT!", 10.0)]
    [DataRow("#BLOCKED!", 11.0)]
    [DataRow("#UNKNOWN!", 12.0)]
    [DataRow("#FIELD!", 13.0)]
    [DataRow("#CALC!", 14.0)]
    public void Given_All14StandardErrors_When_EvaluatingErrorType_Then_ReturnsCanonicalNumericCode(
        string errorLiteral,
        double expectedCode)
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("E", [])];

        // Act
        FormulaValue actual = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "E", "=ERROR.TYPE(" + errorLiteral + ")");

        // Assert
        Assert.AreEqual(FormulaValueKind.Number, actual.Kind);
        Assert.AreEqual(expectedCode, actual.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試所有 19 個離線外部／Web／OLAP／COM 函數皆決定性回傳 <c>#CONNECT!</c> 或 <c>#N/A</c>，絕不回傳 <c>#NAME?</c>。
    /// </summary>
    [TestMethod]
    [DataRow("=WEBSERVICE(\"https://example.com\")", "#CONNECT!")]
    [DataRow("=STOCKHISTORY(\"MSFT\", 44000)", "#CONNECT!")]
    [DataRow("=RTD(\"prog\", \"\", \"topic\")", "#CONNECT!")]
    [DataRow("=CUBEVALUE(\"conn\", \"m\")", "#CONNECT!")]
    [DataRow("=CUBEMEMBER(\"conn\", \"m\")", "#CONNECT!")]
    [DataRow("=CUBEMEMBERPROPERTY(\"conn\", \"m\", \"p\")", "#CONNECT!")]
    [DataRow("=CUBERANKEDMEMBER(\"conn\", \"s\", 1)", "#CONNECT!")]
    [DataRow("=CUBESET(\"conn\", \"s\")", "#CONNECT!")]
    [DataRow("=CUBESETCOUNT(\"s\")", "#CONNECT!")]
    [DataRow("=CUBEKPIMEMBER(\"conn\", \"k\", 1)", "#CONNECT!")]
    [DataRow("=PY(\"1+1\")", "#CONNECT!")]
    [DataRow("=IMAGE(\"https://example.com/a.png\")", "#CONNECT!")]
    [DataRow("=TRANSLATE(\"hi\", \"en\", \"zh-Hant\")", "#CONNECT!")]
    [DataRow("=DETECTLANGUAGE(\"hello\")", "#CONNECT!")]
    [DataRow("=SQL.REQUEST(\"dsn\", \"SELECT 1\")", "#CONNECT!")]
    [DataRow("=COPILOT(\"summarize\")", "#CONNECT!")]
    [DataRow("=CALL(\"lib\", \"fn\", \"I\")", "#N/A")]
    [DataRow("=REGISTER.ID(\"lib\", \"fn\")", "#N/A")]
    [DataRow("=FIELDVALUE(A1, \"Price\")", "#N/A")]
    public void Given_OfflineExternalFunctionStubs_When_Evaluating_Then_ReturnsDeterministicStubErrorNeverNameError(
        string formula,
        string expectedError)
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("X", [])];

        // Act
        FormulaValue actual = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "X", formula);

        // Assert
        Assert.AreEqual(FormulaValueKind.Error, actual.Kind);
        Assert.AreEqual(expectedError, actual.ErrorCode);
        Assert.AreNotEqual(FormulaValue.NameError, actual.ErrorCode);
    }

    /// <summary>
    /// 測試工程進位轉換（含 10/30/40 位元二補數負數與 <c>places</c> 補零）、位元運算、<c>DELTA</c>、<c>GESTEP</c> 與 <c>ERF</c>/<c>ERFC</c>。
    /// </summary>
    [TestMethod]
    public void Given_BaseBitAndErrorEngineeringFormulas_When_Evaluating_Then_MatchesExcelTwoComplementAndPrecision()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("B", [])];

        // Act
        FormulaValue vBinNeg = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=BIN2DEC(\"1111111111\")");
        FormulaValue vBinMin = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=BIN2DEC(\"1000000000\")");
        FormulaValue vDec2BinNeg = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=DEC2BIN(-1)");
        FormulaValue vDec2HexPad = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=DEC2HEX(100, 4)");
        FormulaValue vHex2DecNeg = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=HEX2DEC(\"FFFFFFFFFF\")");
        FormulaValue vOct2HexNeg = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=OCT2HEX(\"7777777777\")");
        FormulaValue vBitAnd = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=BITAND(13, 25)");
        FormulaValue vBitOr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=BITOR(23, 10)");
        FormulaValue vBitXor = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=BITXOR(5, 3)");
        FormulaValue vBitL = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=BITLSHIFT(4, 2)");
        FormulaValue vBitR = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=BITRSHIFT(13, 2)");
        FormulaValue vDelta = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=DELTA(5, 5) + DELTA(5, 4)");
        FormulaValue vGeStep = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=GESTEP(5, 4) + GESTEP(3, 4)");
        FormulaValue vErf1 = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=ERF.PRECISE(1)");
        FormulaValue vErfRange = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=ERF(0, 1)");
        FormulaValue vErfc3 = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "B", "=ERFC.PRECISE(3)");

        // Assert
        Assert.AreEqual(-1.0, vBinNeg.NumberValue, 1e-12);
        Assert.AreEqual(-512.0, vBinMin.NumberValue, 1e-12);
        Assert.AreEqual("1111111111", vDec2BinNeg.TextValue);
        Assert.AreEqual("0064", vDec2HexPad.TextValue);
        Assert.AreEqual(-1.0, vHex2DecNeg.NumberValue, 1e-12);
        Assert.AreEqual("FFFFFFFFFF", vOct2HexNeg.TextValue);
        Assert.AreEqual(9.0, vBitAnd.NumberValue, 1e-12);
        Assert.AreEqual(31.0, vBitOr.NumberValue, 1e-12);
        Assert.AreEqual(6.0, vBitXor.NumberValue, 1e-12);
        Assert.AreEqual(16.0, vBitL.NumberValue, 1e-12);
        Assert.AreEqual(3.0, vBitR.NumberValue, 1e-12);
        Assert.AreEqual(1.0, vDelta.NumberValue, 1e-12);
        Assert.AreEqual(1.0, vGeStep.NumberValue, 1e-12);
        Assert.AreEqual(0.8427007929497149, vErf1.NumberValue, 1e-12);
        Assert.AreEqual(0.8427007929497149, vErfRange.NumberValue, 1e-12);
        Assert.AreEqual(0.00002209049699858544, vErfc3.NumberValue, 1e-12);
    }

    /// <summary>
    /// 測試複數函數（含 <c>i</c>/<c>j</c> 後綴保留與三角／雙曲運算）以及貝索函數 <c>BESSELI</c>、<c>BESSELJ</c>、<c>BESSELK</c>、<c>BESSELY</c>。
    /// </summary>
    [TestMethod]
    public void Given_ComplexAndBesselEngineeringFormulas_When_Evaluating_Then_MatchesAnalyticalValues()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("C", [])];

        // Act
        FormulaValue vCpxJ = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=COMPLEX(3, -4, \"j\")");
        FormulaValue vImAbs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMABS(\"3-4j\")");
        FormulaValue vImConj = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMCONJUGATE(\"3-4j\")");
        FormulaValue vImProd = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMPRODUCT(\"1+2j\", \"3+4j\")");
        FormulaValue vImDiv = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMDIV(\"-5+10i\", \"1+2i\")");
        FormulaValue vImSin = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMREAL(IMSIN(\"1+i\"))");
        FormulaValue vImCosh = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=IMREAL(IMCOSH(\"1+0i\"))");
        FormulaValue vBesselJ0 = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=BESSELJ(1.9, 2)");
        FormulaValue vBesselJLarge = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=BESSELJ(15, 3)");
        FormulaValue vBesselI1 = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=BESSELI(1.5, 1)");
        FormulaValue vBesselK1 = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=BESSELK(1.5, 1)");
        FormulaValue vBesselKLarge = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=BESSELK(5, 2)");
        FormulaValue vBesselY1 = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=BESSELY(2.5, 1)");

        // Assert
        Assert.AreEqual("3-4j", vCpxJ.TextValue);
        Assert.AreEqual(5.0, vImAbs.NumberValue, 1e-12);
        Assert.AreEqual("3+4j", vImConj.TextValue);
        Assert.AreEqual("-5+10j", vImProd.TextValue);
        Assert.AreEqual("3+4i", vImDiv.TextValue);
        Assert.AreEqual(Math.Sin(1.0) * Math.Cosh(1.0), vImSin.NumberValue, 1e-12);
        Assert.AreEqual(Math.Cosh(1.0), vImCosh.NumberValue, 1e-12);

        // Verified against NIST DLMF / Excel reference values
        Assert.AreEqual(0.3299257276923874, vBesselJ0.NumberValue, 1e-10);
        Assert.AreEqual(-0.1940182578202292, vBesselJLarge.NumberValue, 1e-9);
        Assert.AreEqual(0.9816664285779075, vBesselI1.NumberValue, 1e-10);
        Assert.AreEqual(0.2773878004568438, vBesselK1.NumberValue, 1e-10);
        Assert.AreEqual(0.005308943712223458, vBesselKLarge.NumberValue, 1e-10);
        Assert.AreEqual(0.1459181379667752, vBesselY1.NumberValue, 1e-10);
    }

    /// <summary>
    /// 測試 <c>CONVERT</c> 涵蓋全標準單位家族、SI 十進位前綴（含平方／立方單位）、二進位前綴與溫度換算，以及跨家族回傳 <c>#N/A</c>。
    /// </summary>
    [TestMethod]
    public void Given_ConvertUnitFormulas_When_Evaluating_Then_ConvertsAccuratelyAcrossAllFamilies()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("V", [])];

        // Act
        FormulaValue vMass = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(1, \"lbm\", \"kg\")");
        FormulaValue vDist = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(1, \"mi\", \"km\")");
        FormulaValue vTempCF = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(100, \"C\", \"F\")");
        FormulaValue vTempCK = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(0, \"C\", \"K\")");
        FormulaValue vTempReau = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(100, \"C\", \"Reau\")");
        FormulaValue vInfoBin = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(1, \"Kibyte\", \"bit\")");
        FormulaValue vInfoSi = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(1, \"Mbyte\", \"kbyte\")");
        FormulaValue vArea = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(1, \"km2\", \"ha\")");
        FormulaValue vVol = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(1, \"cm3\", \"ml\")");
        FormulaValue vSpeed = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(36, \"km/h\", \"m/s\")");
        FormulaValue vBadFamily = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "V", "=CONVERT(1, \"m\", \"kg\")");

        // Assert
        Assert.AreEqual(0.45359237, vMass.NumberValue, 1e-10);
        Assert.AreEqual(1.609344, vDist.NumberValue, 1e-10);
        Assert.AreEqual(212.0, vTempCF.NumberValue, 1e-10);
        Assert.AreEqual(273.15, vTempCK.NumberValue, 1e-10);
        Assert.AreEqual(80.0, vTempReau.NumberValue, 1e-10);
        Assert.AreEqual(8192.0, vInfoBin.NumberValue, 1e-10);
        Assert.AreEqual(1000.0, vInfoSi.NumberValue, 1e-10);
        Assert.AreEqual(100.0, vArea.NumberValue, 1e-10);
        Assert.AreEqual(1.0, vVol.NumberValue, 1e-10);
        Assert.AreEqual(10.0, vSpeed.NumberValue, 1e-10);
        Assert.AreEqual(FormulaValue.NotAvailableError, vBadFamily.ErrorCode);
    }

    /// <summary>
    /// 測試全部 12 個資料庫函數（<c>DSUM</c>..<c>DVARP</c>）的多列 OR／多欄 AND 準則表、欄位名稱與 1-based 索引以及 <c>DGET</c> 錯誤語意。
    /// </summary>
    [TestMethod]
    public void Given_DatabaseTableAndMultiRowCriteria_When_EvaluatingAll12DFunctions_Then_ReturnsExactAggregates()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("DB",
            [
                // Database A1:C6
                Txt(1, 1, "Tree"), Txt(1, 2, "Height"), Txt(1, 3, "Yield"),
                Txt(2, 1, "Apple"), Num(2, 2, 18), Num(2, 3, 14),
                Txt(3, 1, "Pear"), Num(3, 2, 12), Num(3, 3, 10),
                Txt(4, 1, "Cherry"), Num(4, 2, 13), Num(4, 3, 9),
                Txt(5, 1, "Apple"), Num(5, 2, 14), Num(5, 3, 10),
                Txt(6, 1, "Pear"), Num(6, 2, 9), Num(6, 3, 8),

                // Criteria E1:F3 -> (Tree="Apple" AND Height>10) OR (Tree="Cherry") => rows 2 (14), 4 (9), 5 (10)
                Txt(1, 5, "Tree"), Txt(1, 6, "Height"),
                Txt(2, 5, "Apple"), Txt(2, 6, ">10"),
                Txt(3, 5, "Cherry"),

                // Single-match criteria H1:H2 -> Tree="Cherry" => row 4 (9)
                Txt(1, 8, "Tree"),
                Txt(2, 8, "Cherry"),

                // No-match criteria J1:J2 -> Tree="Mango"
                Txt(1, 10, "Tree"),
                Txt(2, 10, "Mango")
            ])
        ];

        // Act
        FormulaValue vSum = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DSUM(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vAvg = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DAVERAGE(A1:C6, 3, E1:F3)");
        FormulaValue vCount = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DCOUNT(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vCountOmit = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DCOUNT(A1:C6, , E1:F3)");
        FormulaValue vCountA = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DCOUNTA(A1:C6, \"Tree\", E1:F3)");
        FormulaValue vMax = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DMAX(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vMin = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DMIN(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vProd = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DPRODUCT(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vVar = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DVAR(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vVarP = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DVARP(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vStDev = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DSTDEV(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vStDevP = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DSTDEVP(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vGetOne = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DGET(A1:C6, \"Yield\", H1:H2)");
        FormulaValue vGetMany = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DGET(A1:C6, \"Yield\", E1:F3)");
        FormulaValue vGetNone = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DGET(A1:C6, \"Yield\", J1:J2)");

        // Assert (matched yields: 14, 9, 10 -> sum=33, mean=11, ss=(9+4+1)=14)
        Assert.AreEqual(33.0, vSum.NumberValue, 1e-12);
        Assert.AreEqual(11.0, vAvg.NumberValue, 1e-12);
        Assert.AreEqual(3.0, vCount.NumberValue, 1e-12);
        Assert.AreEqual(3.0, vCountOmit.NumberValue, 1e-12);
        Assert.AreEqual(3.0, vCountA.NumberValue, 1e-12);
        Assert.AreEqual(14.0, vMax.NumberValue, 1e-12);
        Assert.AreEqual(9.0, vMin.NumberValue, 1e-12);
        Assert.AreEqual(1260.0, vProd.NumberValue, 1e-12);
        Assert.AreEqual(7.0, vVar.NumberValue, 1e-12);
        Assert.AreEqual(14.0 / 3.0, vVarP.NumberValue, 1e-12);
        Assert.AreEqual(Math.Sqrt(7.0), vStDev.NumberValue, 1e-12);
        Assert.AreEqual(Math.Sqrt(14.0 / 3.0), vStDevP.NumberValue, 1e-12);
        Assert.AreEqual(9.0, vGetOne.NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.NumError, vGetMany.ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, vGetNone.ErrorCode);
    }
}
