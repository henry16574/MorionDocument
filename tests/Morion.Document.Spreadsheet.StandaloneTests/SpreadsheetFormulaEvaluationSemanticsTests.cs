using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Spreadsheet.StandaloneTests;

/// <summary>
/// 驗證 Cycle 2B 深度稽核所修復之 Spreadsheet 公式引擎、525 內建函式、A1 參照改寫器與 XML 相容前綴缺陷。
/// </summary>
[TestClass]
public sealed class SpreadsheetFormulaEvaluationSemanticsTests
{
    /// <summary>
    /// 驗證 8 個條件彙總函式（COUNTIF/COUNTIFS/SUMIF/SUMIFS/AVERAGEIF/AVERAGEIFS/MAXIFS/MINIFS）在準則為錯誤值時可正確比對錯誤儲存格（#1）。
    /// </summary>
    [TestMethod]
    public void Given_ErrorCriteriaValue_When_EvaluatingAllEightConditionalIfFunctions_Then_MatchesErrorCellsCorrectly()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("S1",
            [
                ErrCell(1, 1, FormulaValue.NotAvailableError),
                NumCell(2, 1, 5.0),
                ErrCell(3, 1, FormulaValue.NotAvailableError),
                NumCell(1, 2, 10.0),
                NumCell(2, 2, 20.0),
                NumCell(3, 2, 30.0)
            ])
        ];

        // Act
        FormulaValue countIf = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=COUNTIF(A1:A3, #N/A)");
        FormulaValue countIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=COUNTIFS(A1:A3, #N/A)");
        FormulaValue sumIf = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=SUMIF(A1:A3, #N/A, B1:B3)");
        FormulaValue sumIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=SUMIFS(B1:B3, A1:A3, #N/A)");
        FormulaValue avgIf = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=AVERAGEIF(A1:A3, #N/A, B1:B3)");
        FormulaValue avgIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=AVERAGEIFS(B1:B3, A1:A3, #N/A)");
        FormulaValue maxIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=MAXIFS(B1:B3, A1:A3, #N/A)");
        FormulaValue minIfs = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=MINIFS(B1:B3, A1:A3, #N/A)");

        // Assert
        Assert.AreEqual(2.0, countIf.NumberValue, 1e-12);
        Assert.AreEqual(2.0, countIfs.NumberValue, 1e-12);
        Assert.AreEqual(40.0, sumIf.NumberValue, 1e-12);
        Assert.AreEqual(40.0, sumIfs.NumberValue, 1e-12);
        Assert.AreEqual(20.0, avgIf.NumberValue, 1e-12);
        Assert.AreEqual(20.0, avgIfs.NumberValue, 1e-12);
        Assert.AreEqual(30.0, maxIfs.NumberValue, 1e-12);
        Assert.AreEqual(10.0, minIfs.NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證 FORECAST.ETS 面對溢位目標日期與 NaN 文字輸入時應回傳對應 Excel 錯誤碼而非拋出未處理例外，且正常輸入仍正確預測（#2）。
    /// </summary>
    [TestMethod]
    public void Given_OverflowingOrNaNTargetDate_When_EvaluatingForecastEts_Then_ReturnsExpectedErrorsAndHandlesValidDate()
    {
        // Arrange
        const string overflowFormula = "=FORECAST.ETS(1E308, {10;20;10;20;10;20}, {0;0.1;0.2;0.3;0.4;0.5}, 2)";
        const string nanTextFormula = "=FORECAST.ETS(\"NaN\", {10;20;10;20;10;20}, {1;2;3;4;5;6}, 2)";
        const string validFormula = "=FORECAST.ETS(7, {10;20;10;20;10;20}, {1;2;3;4;5;6}, 2)";

        // Act
        FormulaValue overflowResult = EvalSingle(overflowFormula);
        FormulaValue nanResult = EvalSingle(nanTextFormula);
        FormulaValue validResult = EvalSingle(validFormula);

        // Assert
        Assert.AreEqual(FormulaValue.NumError, overflowResult.ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, nanResult.ErrorCode);
        Assert.IsFalse(validResult.IsError);
        Assert.IsTrue(double.IsFinite(validResult.NumberValue));
    }

    /// <summary>
    /// 驗證 TEXT 科學記號格式在超過 15 位小數佔位與極小次正規數（5E-324）下不拋出例外亦不輸出無限大符號（#3）。
    /// </summary>
    [TestMethod]
    public void Given_LongFractionalAndSubnormalScientificFormats_When_EvaluatingText_Then_FormatsAccuratelyWithoutException()
    {
        // Arrange
        const string longFracFormula = "=TEXT(1234, \"0.0000000000000000E+00\")";
        const string subnormalFormula = "=TEXT(5E-324, \"0.00E+00\")";

        // Act
        FormulaValue longFrac = EvalSingle(longFracFormula);
        FormulaValue subnormal = EvalSingle(subnormalFormula);

        // Assert
        Assert.AreEqual("1.2340000000000000E+03", longFrac.TextValue);
        Assert.AreEqual("4.94E-324", subnormal.TextValue);
    }

    /// <summary>
    /// 驗證 TEXT 條件式區段格式在所有條件皆未命中時會落入無條件備援區段並於負數補上負號，無備援時回傳空字串（#4）。
    /// </summary>
    [TestMethod]
    public void Given_ConditionalFormatSections_When_EvaluatingText_Then_RoutesUnmatchedNumbersToFallbackWithSign()
    {
        // Arrange
        const string threeSectionsLow = "=TEXT(50, \"[>100]\"\"High\"\";[>50]\"\"Med\"\";\"\"Low\"\"\")";
        const string threeSectionsHigh = "=TEXT(150, \"[>100]\"\"High\"\";[>50]\"\"Med\"\";\"\"Low\"\"\")";
        const string twoSectionsPos = "=TEXT(5, \"[>10]\"\"Big\"\";0\")";
        const string twoSectionsNeg = "=TEXT(-5, \"[>10]\"\"Big\"\";0\")";
        const string noFallbackUnmatched = "=TEXT(5, \"[>10]\"\"Big\"\";[<0]\"\"Neg\"\"\")";

        // Act
        FormulaValue rLow = EvalSingle(threeSectionsLow);
        FormulaValue rHigh = EvalSingle(threeSectionsHigh);
        FormulaValue rPos = EvalSingle(twoSectionsPos);
        FormulaValue rNeg = EvalSingle(twoSectionsNeg);
        FormulaValue rNone = EvalSingle(noFallbackUnmatched);

        // Assert
        Assert.AreEqual("Low", rLow.TextValue);
        Assert.AreEqual("High", rHigh.TextValue);
        Assert.AreEqual("5", rPos.TextValue);
        Assert.AreEqual("-5", rNeg.TextValue);
        Assert.AreEqual(string.Empty, rNone.TextValue);
    }

    /// <summary>
    /// 驗證 EvaluateFormula 與 EvalContext.IsDate1904 正確套用 FormulaEvaluationOptions.Use1904DateSystem 選項（#5）。
    /// </summary>
    [TestMethod]
    public void Given_Use1904DateSystemOption_When_EvaluatingSingleFormulaAndWorkbookDom_Then_Applies1904Epoch()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new InMemoryWorksheet("S", [])];
        var opts1904 = new FormulaEvaluationOptions(Use1904DateSystem: true);
        byte[] xlsx = MorionSpreadsheet.Create()
            .AddSheet("S", ws => ws.Cell("A1", c => c.Formula("=DATE(1904,1,2)")))
            .ToBytes();
        WorkbookReadData dom = WorkbookReader.Read(xlsx);

        // Act
        FormulaValue singleVal = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=DATE(1904,1,2)", opts1904);
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> domVals =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(dom, opts1904);

        // Assert
        Assert.AreEqual(1.0, singleVal.NumberValue, 1e-12);
        Assert.AreEqual(1.0, domVals[("S", 1, 1)].NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證 @ 隱式交集運算子面對整欄與整列參照時依邏輯範圍（而非已使用區域截斷結果）取用目前列或欄儲存格（#6a）。
    /// </summary>
    [TestMethod]
    public void Given_FullColumnAndFullRowReferences_When_EvaluatingImplicitIntersection_Then_UsesLogicalFullBounds()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("Sheet1", [NumCell(1, 1, 10.0), NumCell(2, 1, 20.0), NumCell(1, 2, 30.0)]),
            new InMemoryWorksheet("Sheet2",
            [
                FormulaCell(5, 2, "=@Sheet1!A:A"),
                FormulaCell(1, 2, "=@Sheet1!A:A"),
                FormulaCell(5, 3, "=@Sheet1!A:B"),
                FormulaCell(2, 5, "=@Sheet1!1:1")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(FormulaValueKind.Empty, results[("Sheet2", 5, 2)].Kind);
        Assert.AreEqual(10.0, results[("Sheet2", 1, 2)].NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.ValueError, results[("Sheet2", 5, 3)].ErrorCode);
        Assert.AreEqual(FormulaValueKind.Empty, results[("Sheet2", 2, 5)].Kind);
    }

    /// <summary>
    /// 驗證 INDEX 與冒號範圍運算子對整欄與整列參照維持完整邏輯邊界（1,048,576 列 / 16,384 欄）與越界 #REF! 檢查（#6b）。
    /// </summary>
    [TestMethod]
    public void Given_FullColumnAndFullRowReferences_When_EvaluatingIndexAndRangeOperator_Then_PreservesLogicalDimensions()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("S1", [NumCell(1, 1, 1.0), NumCell(2, 1, 2.0), NumCell(3, 1, 3.0)])
        ];

        // Act
        FormulaValue indexBeyondUsed = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=INDEX(A:A, 10)");
        FormulaValue indexOutOfSheet = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=INDEX(A:A, 1048577)");
        FormulaValue rowsOfIndexCol = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ROWS(INDEX(A:C, 0, 2))");
        FormulaValue colsOfIndexRow = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=COLUMNS(INDEX(1:3, 2, 0))");
        FormulaValue rowsOfRangeOp = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=ROWS(A:A:C:C)");

        // Assert
        Assert.AreEqual(FormulaValueKind.Empty, indexBeyondUsed.Kind);
        Assert.AreEqual(FormulaValue.RefError, indexOutOfSheet.ErrorCode);
        Assert.AreEqual(1_048_576.0, rowsOfIndexCol.NumberValue, 1e-12);
        Assert.AreEqual(16_384.0, colsOfIndexRow.NumberValue, 1e-12);
        Assert.AreEqual(1_048_576.0, rowsOfRangeOp.NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證 A1FormulaReferenceRewriter 在冒號後接短函式名或短工作表名時不誤吞左參照，且正確改寫巢狀方括號欄位存取（#7）。
    /// </summary>
    [TestMethod]
    public void Given_ColonBeforeFunctionOrShortSheetOrNestedBracketField_When_RewritingA1References_Then_RewritesWithoutCorruption()
    {
        // Arrange
        const string fnAfterColon = "=SUM(A1:IF(C1>0,B2,B5))";
        const string shortSheetRange = "=Raw!A1:Raw!B2";
        const string nestedField = "=A1.Nested.[Unit Price]";

        // Act
        string shiftedFn = A1FormulaReferenceRewriter.ShiftOnRowInsert(fnAfterColon, 1, 1);
        string renamedSheet = A1FormulaReferenceRewriter.RenameSheet(shortSheetRange, "Raw", "Data");
        string untouchedOtherSheet = A1FormulaReferenceRewriter.ShiftOnRowInsert(shortSheetRange, 1, 1, "Other", "Other");
        string shiftedNested = A1FormulaReferenceRewriter.ShiftOnRowInsert(nestedField, 1, 1);

        // Assert
        Assert.AreEqual("=SUM(A2:IF(C2>0,B3,B6))", shiftedFn);
        Assert.AreEqual("=Data!A1:Data!B2", renamedSheet);
        Assert.AreEqual("=Raw!A1:Raw!B2", untouchedOtherSheet);
        Assert.AreEqual("=A2.Nested.[Unit Price]", shiftedNested);
    }

    /// <summary>
    /// 驗證 ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes 於 LET/LAMBDA 內保留整欄參照（A:A/$A:$A）並為非 ASCII Unicode 參數補上 _xlpm. 前綴（#8）。
    /// </summary>
    [TestMethod]
    public void Given_LetFormulaWithFullColumnRefAndUnicodeParameter_When_AddXmlCompatibilityPrefixes_Then_PreservesColumnRangeAndPrefixesUnicodeParam()
    {
        // Arrange
        const string colRefFormula = "=LET(a, 10, SUM(A:A) + a)";
        const string sheetAbsColRef = "=LET(a, 10, SUM(Sheet1!$A:$A) + a)";
        const string unicodeFormula = "=LET(α, 1, α + 1)";

        // Act
        string rewrittenCol = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(colRefFormula);
        string rewrittenSheetCol = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(sheetAbsColRef);
        string rewrittenUnicode = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(unicodeFormula);

        // Assert
        Assert.AreEqual("=_xlfn.LET(_xlpm.a, 10, SUM(A:A) + _xlpm.a)", rewrittenCol);
        Assert.AreEqual("=_xlfn.LET(_xlpm.a, 10, SUM(Sheet1!$A:$A) + _xlpm.a)", rewrittenSheetCol);
        Assert.AreEqual("=_xlfn.LET(_xlpm.α, 1, _xlpm.α + 1)", rewrittenUnicode);
    }

    /// <summary>
    /// 驗證傳統公式不含現代函式時，ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes 於暖機後執行仍嚴格維持零託管配置（#8 熱路徑守衛）。
    /// </summary>
    [TestMethod]
    public void Given_ClassicFormulaWithoutModernFunctions_When_AddXmlCompatibilityPrefixesAfterWarmup_Then_AllocatesZeroBytes()
    {
        // Arrange
        const string classicFormula = "SUM(A1:A100)+AVERAGE(B1:B100)*IF(C1>0,1,2)";
        _ = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(classicFormula);

        // Act
        long before = GC.GetAllocatedBytesForCurrentThread();
        string result = ExcelFormulaXmlCompatibility.AddXmlCompatibilityPrefixes(classicFormula);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.AreEqual(0L, allocated);
        Assert.IsTrue(ReferenceEquals(classicFormula, result));
    }

    /// <summary>
    /// 驗證 GROUPBY 與 PIVOTBY 在啟用小計（total_depth=2）且 sort_order=0 處理交錯群組資料時，會依外層首次出現順序穩定群聚並輸出單一小計列（#9）。
    /// </summary>
    [TestMethod]
    public void Given_InterleavedGroupsWithSortOrderZeroAndSubtotals_When_EvaluatingGroupByAndPivotBy_Then_EmitsSingleClusteredSubtotalPerOuterKey()
    {
        // Arrange
        const string groupByFormula = "=GROUPBY({\"East\",\"Apple\";\"West\",\"Banana\";\"East\",\"Cherry\"}, {10;20;30}, SUM, 0, 2, 0)";
        const string pivotByFormula = "=PIVOTBY({\"East\",\"Apple\";\"West\",\"Banana\";\"East\",\"Cherry\"}, {\"Q1\";\"Q1\";\"Q1\"}, {10;20;30}, SUM, 0, 2, 0, 0, 0)";

        // Act
        FormulaValue[,] gMat = EvalSingle(groupByFormula).AsArray();
        FormulaValue[,] pMat = EvalSingle(pivotByFormula).AsArray();

        // Assert
        Assert.AreEqual(6, gMat.GetLength(0));
        Assert.AreEqual("East", gMat[2, 0].TextValue);
        Assert.AreEqual(FormulaValueKind.Empty, gMat[2, 1].Kind);
        Assert.AreEqual(40.0, gMat[2, 2].NumberValue, 1e-12);
        Assert.AreEqual("West", gMat[4, 0].TextValue);
        Assert.AreEqual(20.0, gMat[4, 2].NumberValue, 1e-12);
        Assert.AreEqual(7, pMat.GetLength(0));
        Assert.AreEqual("East", pMat[3, 0].TextValue);
        Assert.AreEqual(40.0, pMat[3, 2].NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證 XMATCH 二分搜尋（search_mode=2 與 -2）在含錯誤值之 Excel 排序陣列與工作表範圍快路徑上正確定位目標（#10）。
    /// </summary>
    [TestMethod]
    public void Given_ExcelSortedArrayAndRangeWithErrors_When_EvaluatingBinarySearchXMatch_Then_FindsTargetPosition()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("S1",
            [
                NumCell(1, 1, 10.0),
                NumCell(2, 1, 20.0),
                ErrCell(3, 1, FormulaValue.NotAvailableError),
                ErrCell(4, 1, FormulaValue.NotAvailableError),
                ErrCell(5, 1, FormulaValue.NotAvailableError)
            ])
        ];

        // Act
        FormulaValue arrayAsc = EvalSingle("=XMATCH(20, {10; 20; #N/A; #N/A; #N/A}, 0, 2)");
        FormulaValue rangeAsc = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=XMATCH(20, A1:A5, 0, 2)");
        FormulaValue arrayDesc = EvalSingle("=XMATCH(20, {#N/A; #N/A; 20; 10}, 0, -2)");

        // Assert
        Assert.AreEqual(2.0, arrayAsc.NumberValue, 1e-12);
        Assert.AreEqual(2.0, rangeAsc.NumberValue, 1e-12);
        Assert.AreEqual(3.0, arrayDesc.NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證交叉表版面之 GETPIVOTDATA 在僅指定外層列篩選時會彙總所有符合之明細列，而非僅回傳第一列（#11）。
    /// </summary>
    [TestMethod]
    public void Given_CrossTabPivotWithMultiLevelRowFields_When_EvaluatingGetPivotDataWithPartialFilter_Then_AggregatesAllMatchingRows()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("P",
            [
                TextCell(1, 1, "Sum of Sales"), TextCell(1, 3, "Year"),
                TextCell(2, 1, "Region"), TextCell(2, 2, "Product"), NumCell(2, 3, 2024.0), TextCell(2, 4, "Grand Total"),
                TextCell(3, 1, "East"), TextCell(3, 2, "Apple"), NumCell(3, 3, 10.0), NumCell(3, 4, 10.0),
                TextCell(4, 1, "East"), TextCell(4, 2, "Banana"), NumCell(4, 3, 5.0), NumCell(4, 4, 5.0),
                TextCell(5, 1, "Grand Total"), NumCell(5, 3, 15.0), NumCell(5, 4, 15.0)
            ])
        ];

        // Act
        FormulaValue partialRowSum = SpreadsheetFormulaEvaluator.EvaluateFormula(
            sheets, "P", "=GETPIVOTDATA(\"Sum of Sales\", A1, \"Region\", \"East\", \"Year\", 2024)");
        FormulaValue exactRowVal = SpreadsheetFormulaEvaluator.EvaluateFormula(
            sheets, "P", "=GETPIVOTDATA(\"Sum of Sales\", A1, \"Region\", \"East\", \"Product\", \"Banana\", \"Year\", 2024)");

        // Assert
        Assert.AreEqual(15.0, partialRowSum.NumberValue, 1e-12);
        Assert.AreEqual(5.0, exactRowVal.NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證 COUNTIF 在空運算元序關係準則（">"、">="、"<"、"<="）下依文字對空字串比較規則計算（#12）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyOperandOrderedOperators_When_EvaluatingCountIf_Then_MatchesTextCellsAgainstEmptyString()
    {
        // Arrange
        const string gtFormula = "=COUNTIF({\"apple\", \"banana\", \"\", 5}, \">\")";
        const string geFormula = "=COUNTIF({\"apple\", \"banana\", \"\", 5}, \">=\")";
        const string ltFormula = "=COUNTIF({\"apple\", \"banana\", \"\", 5}, \"<\")";
        const string leFormula = "=COUNTIF({\"apple\", \"banana\", \"\", 5}, \"<=\")";

        // Act
        FormulaValue gt = EvalSingle(gtFormula);
        FormulaValue ge = EvalSingle(geFormula);
        FormulaValue lt = EvalSingle(ltFormula);
        FormulaValue le = EvalSingle(leFormula);

        // Assert
        Assert.AreEqual(2.0, gt.NumberValue, 1e-12);
        Assert.AreEqual(3.0, ge.NumberValue, 1e-12);
        Assert.AreEqual(0.0, lt.NumberValue, 1e-12);
        Assert.AreEqual(1.0, le.NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證 TEXTBEFORE 與 TEXTAFTER 反向多分隔符搜尋優先選取最右結束位置且長度最長之分隔符（#13）。
    /// </summary>
    [TestMethod]
    public void Given_OverlappingMultiDelimitersInReverseSearch_When_EvaluatingTextBeforeAndTextAfter_Then_SelectsRightmostLongestDelimiter()
    {
        // Arrange
        const string beforeFormula = "=TEXTBEFORE(\"foo::bar\", {\"::\", \":\"}, -1)";
        const string afterFormula = "=TEXTAFTER(\"foo::bar\", {\"::\", \":\"}, -1)";

        // Act
        FormulaValue before = EvalSingle(beforeFormula);
        FormulaValue after = EvalSingle(afterFormula);

        // Assert
        Assert.AreEqual("foo", before.TextValue);
        Assert.AreEqual("bar", after.TextValue);
    }

    /// <summary>
    /// 驗證 AMORDEGRC 在極小折舊率下不因 (int)Math.Ceiling 溢位為負數而誤回傳 0（#14）。
    /// </summary>
    [TestMethod]
    public void Given_VerySmallDepreciationRate_When_EvaluatingAmorDegrc_Then_ReturnsExactDepreciationWithoutOverflow()
    {
        // Arrange
        const string formula = "=AMORDEGRC(1000000000000, DATE(2024,1,1), DATE(2024,12,31), 0, 1, 1E-10, 0)";

        // Act
        FormulaValue result = EvalSingle(formula);

        // Assert
        Assert.AreEqual(250.0, result.NumberValue, 1e-9);
    }

    /// <summary>
    /// 驗證工程函式拒絕非有限文字 "Infinity"（回傳 #VALUE!），且資料庫函式正確以錯誤比對處理 "#N/A" 並以文字前綴處理 "Infinity"（#15）。
    /// </summary>
    [TestMethod]
    public void Given_InfinityTextInEngineeringAndErrorLiteralInDatabaseCriteria_When_Evaluated_Then_EnforcesFiniteAndErrorSemantics()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("DB",
            [
                TextCell(1, 1, "Tag"), TextCell(1, 2, "Amount"),
                ErrCell(2, 1, FormulaValue.NotAvailableError), NumCell(2, 2, 10.0),
                TextCell(3, 1, "Infinity Pool"), NumCell(3, 2, 20.0),
                TextCell(1, 4, "Tag"), TextCell(2, 4, "#N/A"),
                TextCell(1, 5, "Tag"), TextCell(2, 5, "Infinity")
            ])
        ];

        // Act
        FormulaValue deltaInf = EvalSingle("=DELTA(\"Infinity\", \"Infinity\")");
        FormulaValue erfInf = EvalSingle("=ERF(\"Infinity\")");
        FormulaValue dcountErr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DCOUNT(A1:B3, \"Amount\", D1:D2)");
        FormulaValue dcountInfPrefix = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "DB", "=DCOUNT(A1:B3, \"Amount\", E1:E2)");

        // Assert
        Assert.AreEqual(FormulaValue.ValueError, deltaInf.ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, erfInf.ErrorCode);
        Assert.AreEqual(1.0, dcountErr.NumberValue, 1e-12);
        Assert.AreEqual(1.0, dcountInfPrefix.NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證 F.TEST 在極端變異數比導致 f 溢位時回傳 0 而非 #NUM!，且 BINOM.DIST/BINOM.DIST.RANGE/BINOM.INV 支援超過 int.MaxValue 之試驗次數（#16）。
    /// </summary>
    [TestMethod]
    public void Given_ExtremeFTestRatioAndLargeBinomTrials_When_EvaluatingDistributionFunctions_Then_AvoidsOverflowErrors()
    {
        // Arrange
        const string fTestFormula = "=F.TEST({0, 1E150}, {0, 1E-100})";
        const string binomDistFormula = "=BINOM.DIST(3000000000, 3000000000, 1, FALSE)";
        const string binomRangeFormula = "=BINOM.DIST.RANGE(3000000000, 1, 3000000000)";
        const string binomInvFormula = "=BINOM.INV(3000000000, 1, 0.5)";

        // Act
        FormulaValue fTest = EvalSingle(fTestFormula);
        FormulaValue binomDist = EvalSingle(binomDistFormula);
        FormulaValue binomRange = EvalSingle(binomRangeFormula);
        FormulaValue binomInv = EvalSingle(binomInvFormula);

        // Assert
        Assert.AreEqual(0.0, fTest.NumberValue, 1e-12);
        Assert.AreEqual(1.0, binomDist.NumberValue, 1e-12);
        Assert.AreEqual(1.0, binomRange.NumberValue, 1e-12);
        Assert.AreEqual(3_000_000_000.0, binomInv.NumberValue, 1e-6);
    }

    /// <summary>
    /// 驗證 BESSELK(750, 800) 在 x > 709 時透過對數縮放遞迴正確計算非零有限結果而非提早下溢為 0（#17）。
    /// </summary>
    [TestMethod]
    public void Given_LargeXAndHighOrderInBesselK_When_Evaluated_Then_ComputesAccurateNonZeroValue()
    {
        // Arrange
        const double expected = 4.63344356278155E-156;

        // Act
        FormulaValue highOrder = EvalSingle("=BESSELK(750, 800)");
        FormulaValue zeroOrder = EvalSingle("=BESSELK(750, 0)");

        // Assert
        Assert.IsFalse(highOrder.IsError);
        Assert.IsTrue(highOrder.NumberValue > 0.0);
        Assert.IsTrue(Math.Abs((highOrder.NumberValue - expected) / expected) < 1e-10);
        Assert.AreEqual(0.0, zeroOrder.NumberValue, 1e-300);
    }

    /// <summary>
    /// 驗證 1904 日期制下 DATE、WEEKDAY、WORKDAY 與 NETWORKDAYS 一致套用 1904 最大序號上限（2957003）（#18）。
    /// </summary>
    [TestMethod]
    public void Given_Date1904System_When_EvaluatingDateFunctionsBeyond1904MaxSerial_Then_ReturnsNumError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new InMemoryWorksheet("D", [])];
        var opts1904 = new FormulaEvaluationOptions(Use1904DateSystem: true);

        // Act
        FormulaValue validMax = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=DATE(9999, 12, 31)", opts1904);
        FormulaValue dateOver = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=DATE(9999, 12, 50)", opts1904);
        FormulaValue weekdayOver = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=WEEKDAY(2958000)", opts1904);
        FormulaValue workdayOver = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=WORKDAY(DATE(9999,12,31), 5)", opts1904);
        FormulaValue networkOver = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "D", "=NETWORKDAYS(DATE(9999,12,31), 2958000)", opts1904);

        // Assert
        Assert.AreEqual(2_957_003.0, validMax.NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.NumError, dateOver.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, weekdayOver.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, workdayOver.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, networkOver.ErrorCode);
    }

    /// <summary>
    /// 驗證 XIRR 保留專案既定之未排序日期現金流收斂契約（#19 保留既有契約）。
    /// </summary>
    [TestMethod]
    public void Given_UnsortedXirrDates_When_Evaluated_Then_PreservesExistingUnsortedConvergenceContract()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("F",
            [
                NumCell(1, 1, 6000.0), NumCell(1, 2, 45658.0),
                NumCell(2, 1, -10000.0), NumCell(2, 2, 45292.0),
                NumCell(3, 1, 5500.0), NumCell(3, 2, 46023.0)
            ])
        ];

        // Act
        FormulaValue result = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "F", "=XIRR(A1:A3, B1:B3)");

        // Assert
        Assert.IsFalse(result.IsError);
        Assert.IsTrue(result.NumberValue > 0.09 && result.NumberValue < 0.11);
    }

    /// <summary>
    /// 驗證 INDIRECT 拒絕開頭含等號 '=' 之參照文字並回傳 #REF!，同時正常參照仍正確解析（#20）。
    /// </summary>
    [TestMethod]
    public void Given_IndirectReferenceWithLeadingEqualsSign_When_Evaluated_Then_ReturnsRefErrorWhileValidRefSucceeds()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new InMemoryWorksheet("S1", [NumCell(1, 1, 42.0)])];

        // Act
        FormulaValue leadingEq = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=INDIRECT(\"=A1\")");
        FormulaValue spacedEq = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=INDIRECT(\" =A1\")");
        FormulaValue validRef = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=INDIRECT(\"A1\")");

        // Assert
        Assert.AreEqual(FormulaValue.RefError, leadingEq.ErrorCode);
        Assert.AreEqual(FormulaValue.RefError, spacedEq.ErrorCode);
        Assert.AreEqual(42.0, validRef.NumberValue, 1e-12);
    }

    /// <summary>
    /// 驗證 SKEW.P 在資料筆數少於 3 筆時回傳 #DIV/0!，且 3 筆以上正常計算（#21）。
    /// </summary>
    [TestMethod]
    public void Given_FewerThanThreeValues_When_EvaluatingSkewP_Then_ReturnsDivZeroError()
    {
        // Arrange
        const string twoValuesFormula = "=SKEW.P(1, 5)";
        const string oneValueFormula = "=SKEW.P(1)";
        const string threeValuesFormula = "=SKEW.P(1, 2, 6)";

        // Act
        FormulaValue twoVals = EvalSingle(twoValuesFormula);
        FormulaValue oneVal = EvalSingle(oneValueFormula);
        FormulaValue threeVals = EvalSingle(threeValuesFormula);

        // Assert
        Assert.AreEqual(FormulaValue.DivZeroError, twoVals.ErrorCode);
        Assert.AreEqual(FormulaValue.DivZeroError, oneVal.ErrorCode);
        Assert.IsFalse(threeVals.IsError);
        Assert.IsTrue(threeVals.NumberValue > 0.5 && threeVals.NumberValue < 0.7);
    }

    /// <summary>
    /// 驗證 VLOOKUP 與 HLOOKUP 在欄／列索引超過 int.MaxValue 時正確回傳 #REF!（而非溢位為負數回傳 #VALUE!），小於 1 則回傳 #VALUE!（#22）。
    /// </summary>
    [TestMethod]
    public void Given_IndexExceedingIntMaxValue_When_EvaluatingVLookupAndHLookup_Then_ReturnsRefErrorNotValueError()
    {
        // Arrange
        const string vlookupOverflow = "=VLOOKUP(1, {1, 2}, 3000000000, FALSE)";
        const string hlookupOverflow = "=HLOOKUP(1, {1; 2}, 3000000000, FALSE)";
        const string vlookupZero = "=VLOOKUP(1, {1, 2}, 0, FALSE)";

        // Act
        FormulaValue vOver = EvalSingle(vlookupOverflow);
        FormulaValue hOver = EvalSingle(hlookupOverflow);
        FormulaValue vZero = EvalSingle(vlookupZero);

        // Assert
        Assert.AreEqual(FormulaValue.RefError, vOver.ErrorCode);
        Assert.AreEqual(FormulaValue.RefError, hOver.ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, vZero.ErrorCode);
    }

    private static FormulaValue EvalSingle(string formula)
    {
        IReadOnlyList<InMemoryWorksheet> sheets = [new InMemoryWorksheet("S1", [])];
        return SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", formula);
    }

    private static InMemorySpreadsheetCell NumCell(int row, int col, double value) =>
        new(row, col, SpreadsheetReadValueType.Number, null, NumericValue: value);

    private static InMemorySpreadsheetCell TextCell(int row, int col, string text) =>
        new(row, col, SpreadsheetReadValueType.Text, text);

    private static InMemorySpreadsheetCell ErrCell(int row, int col, string errorCode) =>
        new(row, col, SpreadsheetReadValueType.Error, errorCode);

    private static InMemorySpreadsheetCell FormulaCell(int row, int col, string formula) =>
        new(row, col, SpreadsheetReadValueType.Empty, null, Formula: formula);
}
