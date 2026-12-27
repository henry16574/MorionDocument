using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Charts;
using Morion.Document.Merge;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

/// <summary>針對 Spreadsheet、Formula Engine、Charts、WorkbookTemplateEditor 與 WorkbookMerger 深層稽核修復項目之回歸單元測試套件。</summary>
[TestClass]
public sealed class SwarmSpreadsheetDeepAuditTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly double[] ChartMonthlyValues = [100.0, 200.0];
    private static readonly double[] ChartTaxGrossValues = [0.10, 2000.0];

    private static InMemorySpreadsheetCell Num(int r, int c, double v) =>
        new(r, c, SpreadsheetReadValueType.Number, v.ToString(System.Globalization.CultureInfo.InvariantCulture), NumericValue: v);

    private static InMemorySpreadsheetCell Txt(int r, int c, string s) =>
        new(r, c, SpreadsheetReadValueType.Text, s);

    private static double RequireDouble(SpreadsheetCellData? cell)
    {
        Assert.IsNotNull(cell);
        Assert.IsTrue(cell.TryGetDouble(out double value));
        return value;
    }

    private static XDocument ReadZipXml(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = zip.GetEntry(entryPath) ?? throw new InvalidOperationException($"Missing entry '{entryPath}'.");
        using Stream stream = entry.Open();
        return OoxmlXmlSecurity.LoadSecureXDocument(stream);
    }

    /// <summary>測試混合鎖定之單格範圍（如 <c>$A$1:A1</c>）解析後應保留 <see cref="A1RangeKind.Cells"/> 與雙端點格式，且向下複製平移時正確展開為累計範圍 <c>$A$1:A2</c>（正面測試）。</summary>
    [TestMethod]
    public void Given_MixedAnchorDegenerateRange_When_ParsingAndTranslatingFormula_Then_PreservesRangeAndExpandsRunningTotal()
    {
        // Arrange
        const string rawRange = "$A$1:A1";
        const string runningTotalFormula = "=SUM($A$1:A1)";

        // Act
        A1Range parsed = A1Range.Parse(rawRange);
        string formatted = parsed.ToA1String();
        string translated = A1FormulaReferenceRewriter.TranslateFormula(runningTotalFormula, rowDelta: 1, colDelta: 0);

        // Assert
        Assert.AreEqual(A1RangeKind.Cells, parsed.Kind);
        Assert.IsTrue(parsed.IsSingleCell);
        Assert.AreEqual("$A$1:A1", formatted);
        Assert.AreEqual("=SUM($A$1:A2)", translated);
    }

    /// <summary>測試混合鎖定範圍向上平移超出列 1 邊界時，公式重寫器應將無效範圍轉為 <c>#REF!</c>（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_MixedAnchorRangeAtTopRow_When_TranslatingUpwardOutOfBounds_Then_EmitsRefError()
    {
        // Arrange
        const string formula = "=SUM($A$1:A1)";

        // Act
        string translated = A1FormulaReferenceRewriter.TranslateFormula(formula, rowDelta: -1, colDelta: 0);

        // Assert
        Assert.AreEqual("=SUM(#REF!)", translated);
    }

    /// <summary>測試分別加單引號與混合引號之 3D 跨工作表範圍（如 <c>'Sheet 1':'Sheet 3'!A1:B5</c>、<c>'Sheet 1':Sheet3!A1</c>、<c>Sheet1:'Sheet 3'!A1</c>）能精準解析並重寫工作表名稱（正面測試）。</summary>
    [TestMethod]
    public void Given_SeparatelyQuotedAndMixed3DSheetRanges_When_ParsingAndRenamingSheets_Then_ParsesEndpointsAndRewritesCleanly()
    {
        // Arrange
        const string formula = "=SUM('Sheet 1':'Sheet 3'!A1:B2)+AVERAGE('Sheet 1':Sheet3!C1)+Sheet1:'Sheet 3'!D1";
        var caseSensitiveMap = new Dictionary<string, string>(StringComparer.Ordinal) { ["sheet 1"] = "Jan Data", ["sheet 3"] = "Mar Data" };

        // Act
        A1Range bothQuoted = A1Range.Parse("'Sheet 1':'Sheet 3'!A1:B5");
        A1Range leftQuoted = A1Range.Parse("'Sheet 1':Sheet3!A1");
        A1Range rightQuoted = A1Range.Parse("Sheet1:'Sheet 3'!A1");
        IReadOnlyList<A1Range> extracted = A1FormulaReferenceRewriter.ExtractReferences(formula);
        string renamed = A1FormulaReferenceRewriter.RenameSheets(formula, caseSensitiveMap);

        // Assert
        Assert.AreEqual("Sheet 1", bothQuoted.SheetName);
        Assert.AreEqual("Sheet 3", bothQuoted.EndSheetName);
        Assert.AreEqual("Sheet 1", leftQuoted.SheetName);
        Assert.AreEqual("Sheet3", leftQuoted.EndSheetName);
        Assert.AreEqual("Sheet1", rightQuoted.SheetName);
        Assert.AreEqual("Sheet 3", rightQuoted.EndSheetName);
        Assert.AreEqual(3, extracted.Count);
        StringAssert.Contains(renamed, "'Jan Data:Mar Data'!A1:B2");
        StringAssert.Contains(renamed, "'Jan Data:Sheet3'!C1");
        StringAssert.Contains(renamed, "'Sheet1:Mar Data'!D1");
    }

    /// <summary>測試格式錯誤之 3D 工作表前綴（如多餘冒號）於 <see cref="A1Range.Parse(string)"/> 應拋出 <see cref="FormatException"/>（反面測試）。</summary>
    [TestMethod]
    public void Given_Malformed3DSheetPrefix_When_ParsingA1Range_Then_ThrowsFormatException()
    {
        // Arrange
        const string malformed = "'Sheet 1':'Sheet 2':'Sheet 3'!A1";

        // Act
        Action act = () => _ = A1Range.Parse(malformed);

        // Assert
        Assert.ThrowsException<FormatException>(act);
    }

    /// <summary>測試結構化表格參照內含單引號跳脫右括號（如 <c>Table1[[#Data],[Col ']]1]]</c>）時，公式平移不會誤改表格欄位亦不遺漏後續儲存格參照（正面邊界測試）。</summary>
    [TestMethod]
    public void Given_FormulaWithEscapedBracketInStructuredReference_When_TranslatingFormula_Then_SkipsStructuredRefAndShiftsTrailingCell()
    {
        // Arrange
        const string formula = "=SUM(Sales[[#Data],[Q1 ']]A1]])+B2";

        // Act
        string shifted = A1FormulaReferenceRewriter.TranslateFormula(formula, rowDelta: 2, colDelta: 1);

        // Assert
        Assert.AreEqual("=SUM(Sales[[#Data],[Q1 ']]A1]])+C4", shifted);
    }

    /// <summary>測試整欄（<c>A:C</c>、<c>$B:$D</c>）、整列（<c>2:5</c>、<c>$2:$5</c>）與混合鎖定單格範圍（<c>$A$1:A1</c>）在 <c>ToR1C1</c> 與 <c>FromR1C1</c> 間雙向無損互轉（正面測試）。</summary>
    [TestMethod]
    public void Given_FullColumnFullRowAndMixedRanges_When_ConvertingBetweenA1AndR1C1_Then_RoundTripsExactExcelSyntax()
    {
        // Arrange
        const string anchor = "A1";

        // Act
        string relColsR1C1 = A1Notation.ToR1C1("A:C", anchor);
        string absColsR1C1 = A1Notation.ToR1C1("$B:$D", anchor);
        string relRowsR1C1 = A1Notation.ToR1C1("2:5", anchor);
        string absRowsR1C1 = A1Notation.ToR1C1("$2:$5", anchor);
        string mixedCellR1C1 = A1Notation.ToR1C1("$A$1:A1", anchor);
        string backRelCols = A1Notation.FromR1C1(relColsR1C1, anchor);
        string backAbsCols = A1Notation.FromR1C1(absColsR1C1, anchor);
        string backRelRows = A1Notation.FromR1C1(relRowsR1C1, anchor);
        string backAbsRows = A1Notation.FromR1C1(absRowsR1C1, anchor);
        string backMixedCell = A1Notation.FromR1C1(mixedCellR1C1, anchor);

        // Assert
        Assert.AreEqual("C:C[2]", relColsR1C1);
        Assert.AreEqual("C2:C4", absColsR1C1);
        Assert.AreEqual("R[1]:R[4]", relRowsR1C1);
        Assert.AreEqual("R2:R5", absRowsR1C1);
        Assert.AreEqual("R1C1:RC", mixedCellR1C1);
        Assert.AreEqual("A:C", backRelCols);
        Assert.AreEqual("$B:$D", backAbsCols);
        Assert.AreEqual("2:5", backRelRows);
        Assert.AreEqual("$2:$5", backAbsRows);
        Assert.AreEqual("$A$1:A1", backMixedCell);
    }

    /// <summary>測試混合欄列軸之非法 R1C1 範圍（如 <c>R2:C3</c>）於 <see cref="A1Notation.FromR1C1"/> 應拋出 <see cref="FormatException"/>（反面測試）。</summary>
    [TestMethod]
    public void Given_MismatchedAxisR1C1Range_When_ConvertingFromR1C1_Then_ThrowsFormatException()
    {
        // Arrange
        const string invalidR1C1 = "R2:C3";

        // Act
        Action act = () => _ = A1Notation.FromR1C1(invalidR1C1, "A1");

        // Assert
        Assert.ThrowsException<FormatException>(act);
    }

    /// <summary>測試 <see cref="WorkbookReader.TryParseCellAddress"/> 面對超過 <c>1,048,576</c> 或造成 32 位元整數溢位之列號字串時應安全回傳 <c>false</c>（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_OverflowingOrOutOfRangeRowDigits_When_TryParseCellAddress_Then_ReturnsFalse()
    {
        // Arrange
        const string aboveMaxRow = "A1048577";
        const string int32OverflowRow = "B4294967297";

        // Act
        bool okAboveMax = WorkbookReader.TryParseCellAddress(aboveMaxRow.AsSpan(), out _, out _);
        bool okOverflow = WorkbookReader.TryParseCellAddress(int32OverflowRow.AsSpan(), out _, out _);

        // Assert
        Assert.IsFalse(okAboveMax);
        Assert.IsFalse(okOverflow);
    }

    /// <summary>測試含有 ZipSlip 路徑穿越項目（如 <c>../evil.xml</c>）之惡意壓縮封包傳入 <see cref="WorkbookReader.Read(byte[])"/> 時應拋出 <see cref="InvalidDataException"/>（反面安全性測試）。</summary>
    [TestMethod]
    public void Given_ZipArchiveWithTraversalEntry_When_ReadingWorkbook_Then_ThrowsInvalidDataException()
    {
        // Arrange
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entry = zip.CreateEntry("../evil.xml");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("<evil/>");
        }
        byte[] maliciousBytes = ms.ToArray();

        // Act
        Action act = () => _ = WorkbookReader.Read(maliciousBytes);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>測試共用公式相對位移（<see cref="WorkbookReader.ShiftFormulaRelativeReferences"/>）不會破壞名稱形似儲存格之結構化表格欄位 <c>Table1[Q1]</c>，同時正確平移一般儲存格與整列範圍（正面測試）。</summary>
    [TestMethod]
    public void Given_SharedFormulaContainingTableColumnNamedLikeCell_When_ShiftingRelativeReferences_Then_PreservesTableColumnAndShiftsCells()
    {
        // Arrange
        const string sharedAnchorFormula = "SUM(Sales[Q1])+A1+SUM(2:2)";

        // Act
        string shifted = WorkbookReader.ShiftFormulaRelativeReferences(sharedAnchorFormula, deltaRow: 1, deltaCol: 1);

        // Assert
        Assert.AreEqual("SUM(Sales[Q1])+B2+SUM(3:3)", shifted);
    }

    /// <summary>測試結構化表格多重範圍修飾詞 <c>[[#Headers],[#Data],[Col]]</c> 與 <c>[[#Data],[#Totals],[Col]]</c> 能正確涵蓋標題列與資料列或資料列與合計列（正面測試）。</summary>
    [TestMethod]
    public void Given_ExcelTableWithHeadersDataAndTotals_When_EvaluatingMultiScopeStructuredRefs_Then_IncludesCombinedRowSpans()
    {
        // Arrange
        IReadOnlyList<SpreadsheetTableMetadata> tables = [new("Orders", "S", "A1:B4", ["Item", "Qty"], HasHeaderRow: true, HasTotalsRow: true)];
        IReadOnlyList<InMemoryWorksheet> evalSheets =
        [
            new("S", [
                Txt(1, 1, "Item"), Txt(1, 2, "Qty"), Txt(2, 1, "Pen"), Num(2, 2, 10),
                Txt(3, 1, "Book"), Num(3, 2, 25), Txt(4, 1, "Total"), Num(4, 2, 35),
                new(6, 1, SpreadsheetReadValueType.Empty, null, Formula: "=ROWS(Orders[[#Headers],[#Data],[Qty]])"),
                new(6, 2, SpreadsheetReadValueType.Empty, null, Formula: "=SUM(Orders[[#Data],[#Totals],[Qty]])"),
                new(6, 3, SpreadsheetReadValueType.Empty, null, Formula: "=ROWS(Orders[[#Headers],[#Data],[#Totals],[Qty]])")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(evalSheets, definedNames: null, tables: tables);

        // Assert
        Assert.AreEqual(3.0, results[("S", 6, 1)].NumberValue, 1e-12);
        Assert.AreEqual(70.0, results[("S", 6, 2)].NumberValue, 1e-12);
        Assert.AreEqual(4.0, results[("S", 6, 3)].NumberValue, 1e-12);
    }

    /// <summary>測試結構化表格非連續範圍組合 <c>[[#Headers],[#Totals],[Qty]]</c> 應依 Excel 規範回傳 <c>#REF!</c>（反面測試）。</summary>
    [TestMethod]
    public void Given_NonContiguousHeadersAndTotalsStructuredRef_When_Evaluating_Then_ReturnsRefError()
    {
        // Arrange
        IReadOnlyList<SpreadsheetTableMetadata> tables = [new("Orders", "S", "A1:B4", ["Item", "Qty"], HasHeaderRow: true, HasTotalsRow: true)];
        IReadOnlyList<InMemoryWorksheet> evalSheets =
        [
            new("S", [
                Txt(1, 1, "Item"), Txt(1, 2, "Qty"), Txt(2, 1, "Pen"), Num(2, 2, 10),
                Txt(3, 1, "Book"), Num(3, 2, 25), Txt(4, 1, "Total"), Num(4, 2, 35),
                new(6, 1, SpreadsheetReadValueType.Empty, null, Formula: "=COUNTA(Orders[[#Headers],[#Totals],[Qty]])")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(evalSheets, definedNames: null, tables: tables);

        // Assert
        Assert.IsTrue(results[("S", 6, 1)].IsError);
        Assert.AreEqual(FormulaValue.RefError, results[("S", 6, 1)].ErrorCode);
    }

    /// <summary>測試 <c>REDUCE</c> 與 <c>SCAN</c> 在省略 <c>initial_value</c> 時以陣列首元素作為累加器初值並自第二個元素開始呼叫 <c>LAMBDA</c>（正面測試）。</summary>
    [TestMethod]
    public void Given_OmittedInitialValue_When_EvaluatingReduceAndScan_Then_SeedsWithFirstElementAndSkipsFirstInvocation()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("S", [Num(1, 1, 2)])];

        // Act
        FormulaValue reduceProd = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=REDUCE(, {2,4,6}, LAMBDA(a,v, a*v))");
        FormulaValue reduceSingle = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=REDUCE(, {42}, LAMBDA(a,v, a+v+100))");
        FormulaValue scanConcat = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=SCAN(, {\"A\",\"B\",\"C\"}, LAMBDA(a,v, a&\"-\"&v))");

        // Assert
        Assert.AreEqual(48.0, reduceProd.NumberValue, 1e-12);
        Assert.AreEqual(42.0, reduceSingle.NumberValue, 1e-12);
        FormulaValue[,] scanArr = scanConcat.AsArray();
        Assert.AreEqual("A", scanArr[0, 0].TextValue);
        Assert.AreEqual("A-B", scanArr[0, 1].TextValue);
        Assert.AreEqual("A-B-C", scanArr[0, 2].TextValue);
    }

    /// <summary>測試 <c>VSTACK</c>、<c>HSTACK</c>、<c>TOCOL</c> 與 <c>TOROW</c> 支援 3D 跨工作表範圍 <c>S1:S3!A1:A2</c> 並依工作表順序展開（正面測試）。</summary>
    [TestMethod]
    public void Given_ThreeDimensionalSheetRange_When_EvaluatingVStackHStackToColAndToRow_Then_ExpandsSheetsInOrder()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("S1", [Num(1, 1, 10), Num(2, 1, 20)]),
            new("S2", [Num(1, 1, 30), Num(2, 1, 40)]),
            new("S3", [Num(1, 1, 50), Num(2, 1, 60)])
        ];

        // Act
        FormulaValue vStacked = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=VSTACK(S1:S3!A1:A2)");
        FormulaValue hStacked = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=HSTACK(S1:S3!A1:A2)");
        FormulaValue toCol = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=TOCOL(S1:S3!A1:A2)");
        FormulaValue toRow = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S1", "=TOROW(S1:S3!A1:A2)");

        // Assert
        FormulaValue[,] vMat = vStacked.AsArray();
        FormulaValue[,] hMat = hStacked.AsArray();
        Assert.AreEqual(6, vMat.GetLength(0));
        Assert.AreEqual(10.0, vMat[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(60.0, vMat[5, 0].NumberValue, 1e-12);
        Assert.AreEqual(2, hMat.GetLength(0));
        Assert.AreEqual(3, hMat.GetLength(1));
        Assert.AreEqual(50.0, hMat[0, 2].NumberValue, 1e-12);
        Assert.AreEqual(6, toCol.AsArray().GetLength(0));
        Assert.AreEqual(6, toRow.AsArray().GetLength(1));
    }

    /// <summary>測試 <c>PIVOTBY</c> 支援多欄值矩陣（<c>values</c> 含 2 欄以上），且正確計算各欄與總計（正面測試）。</summary>
    [TestMethod]
    public void Given_MultiColumnValuesMatrix_When_EvaluatingPivotBy_Then_ProducesAggregatedColumnsPerPivotSlot()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("P", [
                Txt(1, 1, "East"), Txt(1, 2, "Q1"), Num(1, 3, 10), Num(1, 4, 100),
                Txt(2, 1, "East"), Txt(2, 2, "Q2"), Num(2, 3, 20), Num(2, 4, 200)
            ])
        ];

        // Act
        FormulaValue pivot = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "P", "=PIVOTBY(A1:A2, B1:B2, C1:D2, SUM, 0, 0, 1, 0)");

        // Assert
        FormulaValue[,] mat = pivot.AsArray();
        Assert.AreEqual(3, mat.GetLength(0));
        Assert.AreEqual(5, mat.GetLength(1));
        Assert.AreEqual("East", mat[2, 0].TextValue);
        Assert.AreEqual(10.0, mat[2, 1].NumberValue, 1e-12);
        Assert.AreEqual(100.0, mat[2, 2].NumberValue, 1e-12);
        Assert.AreEqual(20.0, mat[2, 3].NumberValue, 1e-12);
        Assert.AreEqual(200.0, mat[2, 4].NumberValue, 1e-12);
    }

    /// <summary>測試 <c>GROUPBY</c> 與 <c>PIVOTBY</c> 傳入超出定義範圍之 <c>field_headers</c> 或 <c>total_depth</c> 模式碼時應回傳 <c>#VALUE!</c>（反面測試）。</summary>
    [TestMethod]
    public void Given_OutOfRangeHeaderOrTotalDepthMode_When_EvaluatingGroupByAndPivotBy_Then_ReturnsValueError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("P", [Txt(1, 1, "East"), Txt(1, 2, "Q1"), Num(1, 3, 10), Txt(2, 1, "West"), Txt(2, 2, "Q2"), Num(2, 3, 20)])
        ];

        // Act
        FormulaValue badHeaderGroupBy = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "P", "=GROUPBY(A1:A2, C1:C2, SUM, 4)");
        FormulaValue badDepthGroupBy = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "P", "=GROUPBY(A1:A2, C1:C2, SUM, 0, 3)");
        FormulaValue badDepthPivotBy = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "P", "=PIVOTBY(A1:A2, B1:B2, C1:C2, SUM, 0, -3)");

        // Assert
        Assert.AreEqual(FormulaValue.ValueError, badHeaderGroupBy.ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, badDepthGroupBy.ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, badDepthPivotBy.ErrorCode);
    }

    /// <summary>測試 <c>XLOOKUP</c> 與 <c>IFS</c> 於範圍運算子 <c>:</c> 兩側能直接解析為儲存格參照（如 <c>=SUM(XLOOKUP(...):XLOOKUP(...))</c>）（正面測試）。</summary>
    [TestMethod]
    public void Given_XLookupAndIfsInRangeOperator_When_EvaluatingSum_Then_ResolvesCellReferencesForRangeAlgebra()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("R", [
                Txt(1, 1, "Jan"), Num(1, 2, 10), Txt(2, 1, "Feb"), Num(2, 2, 20),
                Txt(3, 1, "Mar"), Num(3, 2, 30), Txt(4, 1, "Apr"), Num(4, 2, 40), Txt(5, 1, "May"), Num(5, 2, 50)
            ])
        ];

        // Act
        FormulaValue xlookupSpanSum = SpreadsheetFormulaEvaluator.EvaluateFormula(
            sheets, "R", "=SUM(XLOOKUP(\"Feb\", A1:A5, B1:B5):XLOOKUP(\"Apr\", A1:A5, B1:B5))");
        FormulaValue ifsSpanSum = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "R", "=SUM(IFS(FALSE, B1, TRUE, B2):B4)");

        // Assert
        Assert.AreEqual(90.0, xlookupSpanSum.NumberValue, 1e-12);
        Assert.AreEqual(90.0, ifsSpanSum.NumberValue, 1e-12);
    }

    /// <summary>測試 <c>XLOOKUP</c> 於範圍運算子中查無鍵值且未提供後備參照時應傳遞 <c>#N/A</c> 錯誤（反面測試）。</summary>
    [TestMethod]
    public void Given_XLookupMissingKeyInRangeOperator_When_EvaluatingSum_Then_ReturnsNotAvailableError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("R", [Txt(1, 1, "Jan"), Num(1, 2, 10), Txt(2, 1, "Feb"), Num(2, 2, 20)])];

        // Act
        FormulaValue missing = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "R", "=SUM(XLOOKUP(\"Dec\", A1:A2, B1:B2):B2)");

        // Assert
        Assert.IsTrue(missing.IsError);
        Assert.AreEqual(FormulaValue.NotAvailableError, missing.ErrorCode);
    }

    /// <summary>測試 <c>ADDRESS</c> 函數對名稱形似 A1/R1C1 座標或布林保留字之工作表名稱（如 <c>Q1</c>、<c>R1C1</c>、<c>TRUE</c>）自動加上單引號，對一般名稱不加單引號（正面測試）。</summary>
    [TestMethod]
    public void Given_AmbiguousAndPlainSheetNames_When_EvaluatingAddressFunction_Then_QuotesOnlyExcelAmbiguousNames()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("S", [Num(1, 1, 1)])];

        // Act
        FormulaValue q1Sheet = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=ADDRESS(2, 3, 1, TRUE, \"Q1\")");
        FormulaValue r1c1Sheet = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=ADDRESS(2, 3, 1, TRUE, \"R1C1\")");
        FormulaValue boolSheet = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=ADDRESS(2, 3, 1, TRUE, \"TRUE\")");
        FormulaValue plainSheet = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "S", "=ADDRESS(2, 3, 1, TRUE, \"Summary\")");

        // Assert
        Assert.AreEqual("'Q1'!$C$2", q1Sheet.TextValue);
        Assert.AreEqual("'R1C1'!$C$2", r1c1Sheet.TextValue);
        Assert.AreEqual("'TRUE'!$C$2", boolSheet.TextValue);
        Assert.AreEqual("Summary!$C$2", plainSheet.TextValue);
    }

    /// <summary>測試 <c>COUNTIF</c> 與 <c>SUMIF</c> 對數值字串（如 <c>"007"</c>）與數值 <c>7</c> 在相等條件下互通匹配，但大小比較條件（<c>"&gt;5"</c>）僅匹配數值儲存格（正反對照測試）。</summary>
    [TestMethod]
    public void Given_NumericTextAndNumberCells_When_EvaluatingCountIfEqualityAndInequality_Then_MatchesExcelNumericCoercionRules()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("C", [Txt(1, 1, "007"), Num(2, 1, 7), Txt(3, 1, "abc"), Num(4, 1, 10)])];

        // Act
        FormulaValue eqStringCrit = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=COUNTIF(A1:A4, \"007\")");
        FormulaValue eqNumCrit = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=COUNTIF(A1:A4, 7)");
        FormulaValue gtNumCrit = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "C", "=COUNTIF(A1:A4, \">5\")");

        // Assert
        Assert.AreEqual(2.0, eqStringCrit.NumberValue, 1e-12);
        Assert.AreEqual(2.0, eqNumCrit.NumberValue, 1e-12);
        Assert.AreEqual(2.0, gtNumCrit.NumberValue, 1e-12);
    }

    /// <summary>測試 <c>CEILING.MATH</c> 與 <c>FLOOR.MATH</c> 支援動態陣列廣播運算及負數 <c>mode</c> 方向切換（正面測試）。</summary>
    [TestMethod]
    public void Given_ArrayArguments_When_EvaluatingCeilingMathAndFloorMath_Then_BroadcastsAcrossElementsAndModes()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("M", [Num(1, 1, 1)])];

        // Act
        FormulaValue ceilArr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "M", "=CEILING.MATH({2.3,-2.3}, 1, {0,1})");
        FormulaValue floorArr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "M", "=FLOOR.MATH({2.7,-2.7}, 1, {0,1})");

        // Assert
        FormulaValue[,] cMat = ceilArr.AsArray();
        FormulaValue[,] fMat = floorArr.AsArray();
        Assert.AreEqual(3.0, cMat[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(-3.0, cMat[0, 1].NumberValue, 1e-12);
        Assert.AreEqual(2.0, fMat[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(-2.0, fMat[0, 1].NumberValue, 1e-12);
    }

    /// <summary>測試工程進位轉換函數在 <c>places &lt;= 0</c>（即使輸入為負數如 <c>DEC2HEX(-1, 0)</c>）時嚴格回傳 <c>#NUM!</c>，而在合法位數時正確補零（正反測試）。</summary>
    [TestMethod]
    public void Given_ZeroOrValidPlaces_When_EvaluatingDec2HexAndBin2Hex_Then_RejectsZeroPlacesAndPadsPositivePlaces()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("E", [Num(1, 1, 1)])];

        // Act
        FormulaValue negWithZeroPlaces = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "E", "=DEC2HEX(-1, 0)");
        FormulaValue binWithZeroPlaces = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "E", "=BIN2HEX(\"1111111111\", 0)");
        FormulaValue validPadded = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "E", "=DEC2HEX(15, 4)");

        // Assert
        Assert.AreEqual(FormulaValue.NumError, negWithZeroPlaces.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, binWithZeroPlaces.ErrorCode);
        Assert.AreEqual("000F", validPadded.TextValue);
    }

    /// <summary>測試長天期貸款 <c>RATE(2080, -100, 150000)</c> 透過區間二分與牛頓混合法穩定收斂，且 <c>XIRR</c> 支援未排序日期現金流（正面測試）。</summary>
    [TestMethod]
    public void Given_LongTermRateAndUnsortedXirrDates_When_EvaluatingFinancialSolvers_Then_ConvergesToExactRoots()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("F", [Num(1, 1, 6000), Num(1, 2, 45658), Num(2, 1, -10000), Num(2, 2, 45292), Num(3, 1, 5500), Num(3, 2, 46023)])
        ];

        // Act
        FormulaValue longRate = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "F", "=RATE(2080, -100, 150000)");
        FormulaValue pmtCheck = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "F", "=PMT(RATE(2080, -100, 150000), 2080, 150000)");
        FormulaValue unsortedXirr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "F", "=XIRR(A1:A3, B1:B3)");

        // Assert
        Assert.IsFalse(longRate.IsError);
        Assert.AreEqual(-100.0, pmtCheck.NumberValue, 1e-6);
        Assert.IsFalse(unsortedXirr.IsError);
        Assert.IsTrue(unsortedXirr.NumberValue > 0.09 && unsortedXirr.NumberValue < 0.11);
    }

    /// <summary>測試無正負號變化之現金流於 <c>RATE</c> 與 <c>XIRR</c> 應回傳 <c>#NUM!</c>（反面測試）。</summary>
    [TestMethod]
    public void Given_AllPositiveCashFlows_When_EvaluatingRateAndXirr_Then_ReturnsNumError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("F", [Num(1, 1, 1000), Num(1, 2, 45292), Num(2, 1, 2000), Num(2, 2, 45658)])];

        // Act
        FormulaValue impossibleRate = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "F", "=RATE(12, 100, 1000)");
        FormulaValue impossibleXirr = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "F", "=XIRR(A1:A2, B1:B2)");

        // Assert
        Assert.AreEqual(FormulaValue.NumError, impossibleRate.ErrorCode);
        Assert.AreEqual(FormulaValue.NumError, impossibleXirr.ErrorCode);
    }

    /// <summary>測試 <c>TEXT</c> 自訂數值格式支援多段整數遮罩（<c>000-000-0000</c>）、<c>?</c> 空白補齊、純文字區段與純小數點遮罩（<c>.00</c>）（正面測試）。</summary>
    [TestMethod]
    public void Given_CustomGroupedPaddedAndLiteralMasks_When_EvaluatingTextFunction_Then_FormatsExactExcelStrings()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets = [new("T", [Num(1, 1, 1)])];

        // Act
        FormulaValue phone = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "T", "=TEXT(1234567890, \"000-000-0000\")");
        FormulaValue qPad = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "T", "=TEXT(5, \"??0\")");
        FormulaValue pureLit = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "T", "=TEXT(42, \"\"\"Positive\"\"\")");
        FormulaValue dotOnly = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "T", "=TEXT(42.5, \".00\")");
        FormulaValue dotSubOne = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "T", "=TEXT(0.5, \".00\")");

        // Assert
        Assert.AreEqual("123-456-7890", phone.TextValue);
        Assert.AreEqual("  5", qPad.TextValue);
        Assert.AreEqual("Positive", pureLit.TextValue);
        Assert.AreEqual("42.50", dotOnly.TextValue);
        Assert.AreEqual(".50", dotSubOne.TextValue);
    }

    /// <summary>測試 <see cref="WorkbookBuilder"/> 寫入 <c>NaN</c>、重複超連結、儲存格同名表格（<c>Q1</c>）、重複合併範圍及左右框線時通過 OpenXmlValidator 零錯誤驗證（正面與邊界整合測試）。</summary>
    [TestMethod]
    public void Given_WorkbookWithNonFiniteNumbersDuplicateLinksAndAmbiguousTableName_When_BuildingPackage_Then_PassesOpenXmlValidator()
    {
        // Arrange
        WorkbookBuilder builder = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws => ws
                .Cell("A1", c => c.Text("Code").LeftBorder(SpreadsheetBorderStyle.Thin).RightBorder(SpreadsheetBorderStyle.Medium))
                .Cell("B1", c => c.Text("Amount"))
                .Cell("A2", c => c.Text("OK")).Cell("B2", c => c.Number(120.0))
                .Cell("A3", c => c.Text("Bad")).Cell("B3", c => c.Number(double.NaN))
                .AddHyperlink("A2", "https://old.example.com", "Old")
                .AddHyperlink("A2", "https://new.example.com", "New")
                .MergeCells("Data!$D$2:$E$3").MergeCells("E3:D2")
                .AutoFilter("Data!$A$1:$B$3")
                .AddExcelTable("Q1", "A1:B3"))
            .AddSheet("Pivot", ws => ws.AddPivotTable(pt => pt.SourceSheet("Data", "A1:B3").AddRowField("Code").AddValueField("Amount")));

        // Act
        byte[] xlsx = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData read = MorionDocument.ReadWorkbook(xlsx);
        XDocument sheetXml = ReadZipXml(xlsx, "xl/worksheets/sheet1.xml");
        XDocument tableXml = ReadZipXml(xlsx, "xl/tables/table1.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(SpreadsheetReadValueType.Error, read.GetSheet("Data").GetCell("B3")!.ValueType);
        Assert.AreEqual("#NUM!", read.GetSheet("Data").GetCell("B3")!.AsString());
        Assert.AreEqual(1, sheetXml.Descendants(S + "hyperlink").Count());
        Assert.AreEqual(1, sheetXml.Descendants(S + "mergeCell").Count());
        Assert.AreEqual("T_Q1", (string?)tableXml.Root?.Attribute("name"));
    }

    /// <summary>測試動態陣列溢位寫入含有 <c>&lt;extLst&gt;</c> 之目標儲存格時，<c>&lt;v&gt;</c> 必須插入於 <c>&lt;extLst&gt;</c> 之前以符合 ECMA-376 <c>CT_Cell</c> 子元素順序（正面結構測試）。</summary>
    [TestMethod]
    public void Given_SpillTargetCellContainingExtLst_When_ApplyingSpilledScalarValue_Then_InsertsValueBeforeExtLst()
    {
        // Arrange
        var cellEl = new XElement(S + "c", new XAttribute("r", "B2"), new XElement(S + "extLst", new XElement(S + "ext")));

        // Act
        SpreadsheetFormulaEvaluator.ApplyScalarValueToSpilledCellElement(cellEl, S, FormulaValue.FromNumber(99.0));
        List<string> childNames = cellEl.Elements().Select(e => e.Name.LocalName).ToList();

        // Assert
        Assert.AreEqual(2, childNames.Count);
        Assert.AreEqual("v", childNames[0]);
        Assert.AreEqual("extLst", childNames[1]);
    }

    /// <summary>測試 <see cref="WorkbookTemplateEditor"/> 寫入 1900-03-01 前日期無閏年偏差，且重新命名工作表與插入列會同步更新圖表、資料驗證、條件式格式與樞紐快取並通過 OpenXmlValidator（正面整合測試）。</summary>
    [TestMethod]
    public void Given_WorkbookWithChartValidationCondFormatAndPivot_When_EditingDatesRenamingSheetAndInsertingRow_Then_UpdatesAllReferencesAndValidates()
    {
        // Arrange
        byte[] seed = MorionDocument.CreateWorkbook()
            .AddNamedRange("SalesRange", "Sales!$B$2:$B$3")
            .AddSheet("Sales", ws => ws
                .SetRange("A1:B3", new object?[][] { new object?[] { "Month", "Amount" }, new object?[] { "Jan", 100.0 }, new object?[] { "Feb", 200.0 } })
                .AddChart(c => c.Type(ChartType.Column).Title("Monthly").Categories("Jan", "Feb")
                    .CategoryFormula("Sales!$A$2:$A$3")
                    .AddSeries("Rev", ChartMonthlyValues, valuesFormulaRef: "Sales!$B$2:$B$3"),
                    "D1", "I12"))
            .AddSheet("Report", ws => ws
                .Cell("A1", c => c.Formula("=SUM(Sales!B2:B3)"))
                .Cell("A2", c => c.Number(150.0))
                .AddConditionalFormatting("A2:A2", cf => cf.WhenCellValue(ConditionalOperator.GreaterThan, "Sales!$B$2", fillHex: "#FFEBEE", fontColorHex: "#B71C1C"))
                .AddDataValidation("A2:A2", dv => dv.WholeNumber(ConditionalOperator.Between, "Sales!$B$2", "Sales!$B$3"))
                .AddPivotTable(pt => pt.SourceSheet("Sales", "A1:B3").AddRowField("Month").AddValueField("Amount")))
            .ToBytes();

        // Act
        WorkbookTemplateEditor editor = MorionDocument.OpenWorkbookTemplate(seed);
        editor.SetCellValue("Report!B1", new DateTime(1900, 1, 15, 0, 0, 0, DateTimeKind.Utc))
            .SetCellValue("Report!B2", new DateTime(1900, 2, 28, 0, 0, 0, DateTimeKind.Utc))
            .RenameSheet("Sales", "Revenue Data")
            .InsertRow("Revenue Data", row1Based: 2, count: 1);
        byte[] edited = editor.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(edited);
        XDocument chartXml = ReadZipXml(edited, "xl/charts/chart1.xml");
        XDocument reportXml = ReadZipXml(edited, "xl/worksheets/sheet2.xml");
        XDocument pivotCacheXml = ReadZipXml(edited, "xl/pivotCache/pivotCacheDefinition1.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(15.0, RequireDouble(wb.GetSheet("Report").GetCell("B1")), 1e-12);
        Assert.AreEqual(59.0, RequireDouble(wb.GetSheet("Report").GetCell("B2")), 1e-12);
        Assert.AreEqual("SUM('Revenue Data'!B3:B4)", wb.GetSheet("Report").GetCell("A1")!.Formula);
        Assert.AreEqual("'Revenue Data'!$B$3:$B$4", wb.DefinedNames[0].Formula);
        List<string> chartFormulas = chartXml.Descendants(C + "f").Select(e => e.Value).ToList();
        Assert.AreEqual("'Revenue Data'!$A$3:$A$4", chartFormulas[0]);
        Assert.AreEqual("'Revenue Data'!$B$3:$B$4", chartFormulas[1]);
        StringAssert.Contains(reportXml.Descendants(S + "cfRule").Elements(S + "formula").Single().Value, "'Revenue Data'!$B$3");
        StringAssert.Contains(reportXml.Descendants(S + "dataValidation").Elements(S + "formula1").Single().Value, "'Revenue Data'!$B$3");
        Assert.AreEqual("Revenue Data", (string?)pivotCacheXml.Descendants(S + "worksheetSource").Single().Attribute("sheet"));
    }

    /// <summary>測試 <see cref="WorkbookMerger"/> 合併多個活頁簿時完整保留並重映射 <c>definedNames</c>、工作表背景圖片 <c>&lt;picture&gt;</c> 關聯與重命名工作表之圖表公式，且通過 OpenXmlValidator（正面整合測試）。</summary>
    [TestMethod]
    public void Given_TwoWorkbooksWithCollidingDefinedNamesBackgroundImageAndChart_When_Merging_Then_PreservesAllAssetsAndPassesOpenXmlValidator()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng();
        byte[] wb1 = MorionDocument.CreateWorkbook()
            .AddNamedRange("TaxRate", "Sales!$B$2")
            .AddNamedRange("BaseOnly", "Sales!$B$3")
            .AddSheet("Sales", ws => ws
                .SetRange("A1:B3", new object?[][] { new object?[] { "Label", "Val" }, new object?[] { "Tax", 0.05 }, new object?[] { "Gross", 1000.0 } })
                .Cell("C2", c => c.Formula("=B3*TaxRate")))
            .ToBytes();
        byte[] wb2Raw = MorionDocument.CreateWorkbook()
            .AddNamedRange("TaxRate", "Sales!$B$2")
            .AddNamedRange("RegionRate", "Sales!$B$2", localSheetName: "Sales")
            .AddSheet("Sales", ws => ws
                .SetRange("A1:B3", new object?[][] { new object?[] { "Label", "Val" }, new object?[] { "Tax", 0.10 }, new object?[] { "Gross", 2000.0 } })
                .Cell("C2", c => c.Formula("=B3*TaxRate"))
                .Cell("C3", c => c.Formula("=B3*RegionRate"))
                .AddChart(c => c.Type(ChartType.Line).Title("Trend").Categories("Tax", "Gross")
                    .CategoryFormula("Sales!$A$2:$A$3")
                    .AddSeries("S", ChartTaxGrossValues, valuesFormulaRef: "Sales!$B$2:$B$3"),
                    "D1", "I12"))
            .ToBytes();
        byte[] wb2 = MorionDocument.OpenWorkbookTemplate(wb2Raw).SetSheetBackgroundImage("Sales", png).ToBytes();

        // Act
        byte[] evaluated = MorionDocument.EvaluateWorkbookFormulas(WorkbookMerger.Merge([wb1, wb2]));
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(evaluated, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData read = MorionDocument.ReadWorkbook(evaluated);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, read.Sheets.Count);
        string secondSheetName = read.Sheets[1].Name;
        Assert.AreNotEqual("Sales", secondSheetName);
        Assert.AreEqual(50.0, RequireDouble(read.GetSheet("Sales").GetCell("C2")), 1e-9);
        Assert.AreEqual(200.0, RequireDouble(read.GetSheet(secondSheetName).GetCell("C2")), 1e-9);
        Assert.AreEqual(200.0, RequireDouble(read.GetSheet(secondSheetName).GetCell("C3")), 1e-9);
        Assert.IsTrue(read.DefinedNames.Any(d => d.Name == "BaseOnly" && d.LocalSheetId is null));
    }

    /// <summary>測試 <see cref="WorkbookMerger"/> 在關閉 <see cref="WorkbookMergeOptions.DeduplicateSheetNames"/> 時遇到同名工作表應拋出 <see cref="InvalidOperationException"/>（反面測試）。</summary>
    [TestMethod]
    public void Given_DuplicateSheetNamesWithDeduplicationDisabled_When_MergingWorkbooks_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        byte[] wb1 = MorionDocument.CreateWorkbook().AddSheet("Sales", ws => ws.Cell("A1", c => c.Number(1))).ToBytes();
        byte[] wb2 = MorionDocument.CreateWorkbook().AddSheet("Sales", ws => ws.Cell("A1", c => c.Number(2))).ToBytes();
        var options = new WorkbookMergeOptions { DeduplicateSheetNames = false };

        // Act
        Action act = () => _ = WorkbookMerger.Merge(new[] { wb1, wb2 }, options);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>測試 <c>XLOOKUP</c> 傳入 1×1 陣列查詢鍵（如 <c>{20}</c>）時能完整回傳多欄切片並參與範圍代數，且 <c>TAKE</c> 列或欄數為 <c>0</c> 時回傳 <c>#VALUE!</c>（正反測試）。</summary>
    [TestMethod]
    public void Given_SingleElementArrayLookupAndZeroTakeCount_When_EvaluatingXLookupAndTake_Then_ReturnsFullSliceRangeRefAndValueError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("X", [
                Num(1, 1, 10), Num(1, 2, 100), Num(1, 3, 101),
                Num(2, 1, 20), Num(2, 2, 200), Num(2, 3, 201),
                Num(3, 1, 30), Num(3, 2, 300), Num(3, 3, 301)
            ])
        ];

        // Act
        FormulaValue slice = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "X", "=XLOOKUP({20}, A1:A3, B1:C3)");
        FormulaValue refSum = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "X", "=SUM(XLOOKUP({10}, A1:A3, B1:B3):XLOOKUP({30}, A1:A3, B1:B3))");
        FormulaValue zeroRows = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "X", "=TAKE(A1:C3, 0)");
        FormulaValue zeroCols = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "X", "=TAKE(A1:C3, 2, 0)");

        // Assert
        FormulaValue[,] mat = slice.AsArray();
        Assert.AreEqual(1, mat.GetLength(0));
        Assert.AreEqual(2, mat.GetLength(1));
        Assert.AreEqual(200.0, mat[0, 0].NumberValue, 1e-12);
        Assert.AreEqual(201.0, mat[0, 1].NumberValue, 1e-12);
        Assert.AreEqual(600.0, refSum.NumberValue, 1e-12);
        Assert.AreEqual(FormulaValue.ValueError, zeroRows.ErrorCode);
        Assert.AreEqual(FormulaValue.ValueError, zeroCols.ErrorCode);
    }

    /// <summary>測試於 <see cref="WorkbookBuilder"/> 與 <see cref="WorkbookTemplateEditor"/> 插入 SVG 向量圖時，會自動產生 PNG 點陣後備並附加 <c>asvg:svgBlip</c> 擴充且通過 OpenXmlValidator（正面測試）。</summary>
    [TestMethod]
    public void Given_SvgImageInWorkbookBuilderAndTemplateEditor_When_BuildingAndEditingPackage_Then_EmitsPngFallbackAndSvgBlipExtension()
    {
        // Arrange
        byte[] svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"48\" height=\"32\"><rect width=\"48\" height=\"32\" fill=\"#0F6CBD\"/></svg>");
        byte[] initial = MorionDocument.CreateWorkbook().AddSheet("Graphics", ws => ws.AddImage(svg, "B2", 48, 32)).ToBytes();

        // Act
        byte[] edited = MorionDocument.OpenWorkbookTemplate(initial)
            .AddImageToSheet("Graphics", svg, fromCol1Based: 4, fromRow1Based: 2, widthPx: 64, heightPx: 40)
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);
        XDocument drawingXml = ReadZipXml(edited, "xl/drawings/drawing1.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, drawingXml.Descendants().Count(e => e.Name.LocalName == "svgBlip"));
    }

    /// <summary>測試 <see cref="WorkbookTemplateEditor"/> 支援非 <c>sheet*.xml</c> 路徑工作表之非公式 <c>t="str"</c> 文字替換、內部超連結 <c>location</c> 重命名，以及刪除工作表時清除專屬表格與繪圖組件（正面整合測試）。</summary>
    [TestMethod]
    public void Given_CustomWorksheetPathLiteralStrCellHyperlinkAndExclusiveAssets_When_ReplacingRenamingAndDeletingSheet_Then_UpdatesAndPurgesOrphans()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng();
        byte[] seed = MorionDocument.CreateWorkbook()
            .AddSheet("Main", ws => ws.Cell("A1", c => c.Text("Link")).AddInternalLink("A1", "Target!B2"))
            .AddSheet("Target", ws => ws.Cell("B2", c => c.Number(1)))
            .AddSheet("Disposable", ws => ws
                .SetRange("A1:B2", new object?[][] { new object?[] { "K", "V" }, new object?[] { "A", 1 } })
                .AddExcelTable("DispTbl", "A1:B2")
                .AddImage(png, "D2", 16, 12))
            .ToBytes();
        using var mutatedStream = new MemoryStream();
        using (var srcZip = new ZipArchive(new MemoryStream(seed), ZipArchiveMode.Read))
        using (var dstZip = new ZipArchive(mutatedStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in srcZip.Entries)
            {
                string outName = entry.FullName switch
                {
                    "xl/worksheets/sheet1.xml" => "xl/worksheets/summary.xml",
                    "xl/worksheets/_rels/sheet1.xml.rels" => "xl/worksheets/_rels/summary.xml.rels",
                    _ => entry.FullName
                };
                ZipArchiveEntry outEntry = dstZip.CreateEntry(outName);
                using Stream sIn = entry.Open();
                using Stream sOut = outEntry.Open();
                if (entry.FullName == "xl/worksheets/sheet1.xml")
                {
                    XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(sIn);
                    doc.Descendants(S + "sheetData").Single().Add(
                        new XElement(S + "row", new XAttribute("r", "2"),
                            new XElement(S + "c", new XAttribute("r", "A2"), new XAttribute("t", "str"), new XElement(S + "v", "Owner: {{User}}"))));
                    doc.Save(sOut);
                }
                else if (entry.FullName is "xl/_rels/workbook.xml.rels" or "[Content_Types].xml")
                {
                    using var sr = new StreamReader(sIn, Encoding.UTF8);
                    string xml = sr.ReadToEnd().Replace("worksheets/sheet1.xml", "worksheets/summary.xml", StringComparison.Ordinal);
                    byte[] bytes = Encoding.UTF8.GetBytes(xml);
                    sOut.Write(bytes, 0, bytes.Length);
                }
                else sIn.CopyTo(sOut);
            }
        }

        // Act
        byte[] result = MorionDocument.OpenWorkbookTemplate(mutatedStream.ToArray())
            .ReplaceText("{{User}}", "Alice")
            .RenameSheet("Target", "Target Two")
            .DeleteSheet("Disposable")
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(result, OoxmlDocumentKind.Spreadsheet);
        using var resultStream = new MemoryStream(result);
        OoxmlValidationReport pkgReport = OoxmlPackageValidator.Validate(resultStream);
        WorkbookReadData read = MorionDocument.ReadWorkbook(result);
        XDocument mainXml = ReadZipXml(result, "xl/worksheets/summary.xml");
        using var verifyZip = new ZipArchive(new MemoryStream(result), ZipArchiveMode.Read);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(pkgReport.IsValid, string.Join("; ", pkgReport.Issues.Select(i => i.Message)));
        Assert.AreEqual("Owner: Alice", read.GetSheet("Main").GetCell("A2")!.AsString());
        Assert.AreEqual("'Target Two'!B2", (string?)mainXml.Descendants(S + "hyperlink").Single().Attribute("location"));
        Assert.IsNull(verifyZip.GetEntry("xl/tables/table1.xml"));
        Assert.IsNull(verifyZip.GetEntry("xl/drawings/drawing1.xml"));
    }

    /// <summary>測試 <see cref="WorkbookMerger"/> 合併同名 Excel 表格與內部超連結時，會同步重寫結構化表格公式（<c>Sales[Amount]</c> → <c>Sales_2[Amount]</c>）與超連結 <c>location</c> 並通過套件驗證（正面整合測試）。</summary>
    [TestMethod]
    public void Given_TwoWorkbooksWithCollidingExcelTablesAndInternalHyperlinks_When_Merging_Then_RewritesTableFormulasAndHyperlinkLocations()
    {
        // Arrange
        byte[] wb1 = MorionDocument.CreateWorkbook()
            .AddSheet("Ops", ws => ws
                .SetRange("A1:B3", new object?[][] { new object?[] { "Item", "Amount" }, new object?[] { "A", 10.0 }, new object?[] { "B", 15.0 } })
                .AddExcelTable("Sales", "A1:B3")
                .Cell("D1", c => c.Formula("=SUM(Sales[Amount])")))
            .ToBytes();
        byte[] wb2 = MorionDocument.CreateWorkbook()
            .AddSheet("Ops", ws => ws
                .SetRange("A1:B3", new object?[][] { new object?[] { "Item", "Amount" }, new object?[] { "C", 100.0 }, new object?[] { "D", 250.0 } })
                .AddExcelTable("Sales", "A1:B3")
                .Cell("D1", c => c.Formula("=SUM(Sales[Amount])"))
                .Cell("E1", c => c.Text("Jump"))
                .AddInternalLink("E1", "Ops!A1"))
            .ToBytes();

        // Act
        byte[] merged = MorionDocument.EvaluateWorkbookFormulas(WorkbookMerger.Merge([wb1, wb2]));
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(merged, OoxmlDocumentKind.Spreadsheet);
        using var mergedStream = new MemoryStream(merged);
        OoxmlValidationReport pkgReport = OoxmlPackageValidator.Validate(mergedStream);
        WorkbookReadData read = MorionDocument.ReadWorkbook(merged);
        XDocument sheet2Xml = ReadZipXml(merged, "xl/worksheets/sheet2.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(pkgReport.IsValid, string.Join("; ", pkgReport.Issues.Select(i => i.Message)));
        string renamedSheet = read.Sheets[1].Name;
        Assert.AreEqual(25.0, RequireDouble(read.GetSheet("Ops").GetCell("D1")), 1e-9);
        Assert.AreEqual(350.0, RequireDouble(read.GetSheet(renamedSheet).GetCell("D1")), 1e-9);
        StringAssert.Contains((string?)sheet2Xml.Descendants(S + "hyperlink").Single().Attribute("location"), renamedSheet);
    }

    /// <summary>測試 <see cref="WorkbookReader"/>、<see cref="StreamingWorkbookReader"/> 與 <see cref="SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(byte[])"/> 皆可直接載入並重算 Flat OPC XML 格式之活頁簿位元組（正面測試）。</summary>
    [TestMethod]
    public void Given_FlatOpcWorkbookPayload_When_ReadingStreamingAndEvaluatingFormulas_Then_UnwrapsAndComputesResults()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Flat", ws => ws.AddHeaderRow("K", "V").AddRow("Base", 40.0).Cell("B3", c => c.Formula("=B2+2")))
            .ToBytes();
        byte[] flatBytes = Encoding.UTF8.GetBytes(FlatOpcXmlConverter.ToFlatOpcXml(xlsx));

        // Act
        WorkbookReadData domRead = WorkbookReader.Read(flatBytes);
        using StreamingWorkbookReader streamReader = StreamingWorkbookReader.Open(flatBytes);
        List<SpreadsheetRowData> streamedRows = streamReader.StreamReadRows("Flat", hasHeaderRow: true).ToList();
        byte[] evaluatedOpc = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(flatBytes);
        WorkbookReadData evalRead = WorkbookReader.Read(evaluatedOpc);

        // Assert
        Assert.AreEqual("Base", domRead.GetSheet("Flat").GetCell("A2")!.AsString());
        Assert.AreEqual(2, streamedRows.Count);
        Assert.AreEqual(42.0, RequireDouble(evalRead.GetSheet("Flat").GetCell("B3")), 1e-12);
    }

    /// <summary>測試 <see cref="SpreadsheetCellBuilder.Integer(long)"/> 與 <see cref="WorksheetBuilder.AddRow(object?[])"/> 對超過 IEEE 754 雙精度 53-bit 整數上限之 <c>long</c>、<c>ulong</c> 與高精度 <c>decimal</c> 完整保留精確十進位字面值（正面測試）。</summary>
    [TestMethod]
    public void Given_HighPrecisionInt64UInt64AndDecimalValues_When_BuildingAndReadingWorkbook_Then_PreservesExactDigitsWithoutDoubleRounding()
    {
        // Arrange
        const long above53Bit = 9007199254740993L;
        const ulong maxUInt64 = ulong.MaxValue;
        const decimal exactDec = 123456789012345678.99m;
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Ids", ws => ws
                .Cell("A1", c => c.Integer(above53Bit))
                .AddRow(above53Bit, maxUInt64, exactDec))
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData sheet = wb.GetSheet("Ids");
        bool gotI64 = sheet.GetCell("A1")!.TryGetInt64(out long readI64);
        bool gotRowI64 = sheet.GetCell("A2")!.TryGetInt64(out long readRowI64);
        bool gotDec = sheet.GetCell("C2")!.TryGetDecimal(out decimal readDec);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(gotI64);
        Assert.IsTrue(gotRowI64);
        Assert.IsTrue(gotDec);
        Assert.AreEqual(above53Bit, readI64);
        Assert.AreEqual(above53Bit, readRowI64);
        Assert.AreEqual("9007199254740993", sheet.GetCell("A1")!.AsString());
        Assert.AreEqual("18446744073709551615", sheet.GetCell("B2")!.AsString());
        Assert.AreEqual(exactDec, readDec);
    }
}
