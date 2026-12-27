using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document 1.7.0</c> 端對端 Excel 公式自動重算：
/// 零 ZIP 記憶體求值 (<see cref="SpreadsheetFormulaEvaluator.EvaluateAllFormulas(IReadOnlyList{InMemoryWorksheet})"/>)、
/// 新建工作簿自動快取 (<c>CreateWorkbook().ToBytes()</c> / <c>ToTemplateBytes()</c>)、
/// 範本編修自動重算 (<see cref="WorkbookTemplateEditor"/>)、
/// 試算表轉 PDF 自動重算 (<see cref="OoxmlPdfExporter"/>) 與公式邊界語義稽核。
/// </summary>
[TestClass]
public sealed class SpreadsheetAutoFormulaCalculationTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly string TempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentAutoFormulaCalcTests");

    [TestInitialize]
    public void Setup()
    {
        if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true);
        Directory.CreateDirectory(TempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(TempDir)) Directory.Delete(TempDir, recursive: true);
    }

    #region Part A: 零 ZIP 記憶體公式求值 (EvaluateAllFormulas)

    /// <summary>
    /// 測試 EvaluateAllFormulas 在無 ZIP/XML 序列化下，能正確解析跨多工作表之多層連鎖相依公式 (A1 -> B1 -> C1 -> Sheet2!D1 -> 'Q1 Data'!E1)。
    /// </summary>
    [TestMethod]
    public void Given_InMemoryWorksheetsWithChainedCrossSheetFormulas_When_CallingEvaluateAllFormulas_Then_ResolvesAllMultiLevelDependencies()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Main",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "10", NumericValue: 10.0),
                new(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=A1 * 3"),
                new(1, 3, SpreadsheetReadValueType.Empty, null, Formula: "B1 + 5")
            ]),
            new("Sheet2",
            [
                new(1, 4, SpreadsheetReadValueType.Empty, null, Formula: "=Main!C1 * 2")
            ]),
            new("Q1 Data",
            [
                new(1, 5, SpreadsheetReadValueType.Empty, null, Formula: "=Sheet2!D1 + Main!A1")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            MorionDocument.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(4, results.Count);
        Assert.AreEqual(30.0, results[("Main", 1, 2)].NumberValue, 1e-9);
        Assert.AreEqual(35.0, results[("Main", 1, 3)].NumberValue, 1e-9);
        Assert.AreEqual(70.0, results[("sheet2", 1, 4)].NumberValue, 1e-9);
        Assert.AreEqual(80.0, results[("Q1 Data", 1, 5)].NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試 InMemorySpreadsheetCell 未填入 NumericValue 或 BoolValue 時，EvaluateAllFormulas 應自動從 RawValue 解析數值、布林與日期序列值。
    /// </summary>
    [TestMethod]
    public void Given_InMemoryCellsWithRawNumericAndBooleanStringsWithoutTypedProps_When_CallingEvaluateAllFormulas_Then_CoercesValuesAccurately()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Inputs",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "12.5"),
                new(2, 1, SpreadsheetReadValueType.Number, "7.5"),
                new(3, 1, SpreadsheetReadValueType.Boolean, "TRUE"),
                new(4, 1, SpreadsheetReadValueType.Date, "2026-06-01"),
                new(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=SUM(A1:A2)"),
                new(2, 2, SpreadsheetReadValueType.Empty, null, Formula: "=IF(A3, \"Active\", \"Idle\")"),
                new(3, 2, SpreadsheetReadValueType.Empty, null, Formula: "=A4 > 40000")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(20.0, results[("Inputs", 1, 2)].NumberValue, 1e-9);
        Assert.AreEqual("Active", results[("Inputs", 2, 2)].TextValue);
        Assert.AreEqual(FormulaValueKind.Boolean, results[("Inputs", 3, 2)].Kind);
        Assert.IsTrue(results[("Inputs", 3, 2)].BooleanValue);
    }

    /// <summary>
    /// 測試 EvaluateAllFormulas 遇自身循環與互相循環參照時應回傳 #CIRC! 且可被 IFERROR 安全攔截。
    /// </summary>
    [TestMethod]
    public void Given_InMemoryWorksheetsWithSelfAndMutualCycles_When_CallingEvaluateAllFormulas_Then_ReturnsCircularErrorAndGuardsWithIfError()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Cycles",
            [
                new(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "=A1 + 1"),
                new(2, 1, SpreadsheetReadValueType.Empty, null, Formula: "=A3 + 5"),
                new(3, 1, SpreadsheetReadValueType.Empty, null, Formula: "=A2 * 2"),
                new(4, 1, SpreadsheetReadValueType.Empty, null, Formula: "=IFERROR(A2, \"SafeCycle\")")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(FormulaValue.CircularRefError, results[("Cycles", 1, 1)].ErrorCode);
        Assert.AreEqual(FormulaValue.CircularRefError, results[("Cycles", 2, 1)].ErrorCode);
        Assert.AreEqual(FormulaValue.CircularRefError, results[("Cycles", 3, 1)].ErrorCode);
        Assert.AreEqual("SafeCycle", results[("Cycles", 4, 1)].TextValue);
    }

    /// <summary>
    /// 測試 EvaluateAllFormulas 傳入空工作表清單時應回傳空結果字典（邊界測試）。
    /// </summary>
    [TestMethod]
    public void Given_EmptyWorksheetList_When_CallingEvaluateAllFormulas_Then_ReturnsEmptyDictionary()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> emptySheets = [];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(emptySheets);

        // Assert
        Assert.AreEqual(0, results.Count);
    }

    /// <summary>
    /// 測試 EvaluateAllFormulas 傳入 null 工作表清單時應拋出 ArgumentNullException（反面防禦測試）。
    /// </summary>
    [TestMethod]
    public void Given_NullWorksheetList_When_CallingEvaluateAllFormulas_Then_ThrowsArgumentNullException()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> nullSheets = null!;

        // Act
        Action act = () => SpreadsheetFormulaEvaluator.EvaluateAllFormulas(nullSheets);

        // Assert
        Assert.ThrowsException<ArgumentNullException>(act);
    }

    /// <summary>
    /// 測試 EvaluateAllFormulas 遇無效 0 列索引儲存格時應拋出 ArgumentOutOfRangeException（反面邊界測試）。
    /// </summary>
    [TestMethod]
    public void Given_CellWithZeroRowIndex_When_CallingEvaluateAllFormulas_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Invalid", [new(0, 1, SpreadsheetReadValueType.Number, "5", NumericValue: 5.0)])
        ];

        // Act
        Action act = () => SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試 EvaluateFormula 記憶體多載可直接對工作表清單求值單一公式而無需封裝 ZIP。
    /// </summary>
    [TestMethod]
    public void Given_InMemoryWorksheets_When_CallingEvaluateFormulaConvenience_Then_EvaluatesSingleExpressionDirectly()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Metrics",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "40", NumericValue: 40.0),
                new(2, 1, SpreadsheetReadValueType.Number, "60", NumericValue: 60.0)
            ])
        ];

        // Act
        FormulaValue avg = SpreadsheetFormulaEvaluator.EvaluateFormula(sheets, "Metrics", "=AVERAGE(A1:A2)");

        // Assert
        Assert.AreEqual(FormulaValueKind.Number, avg.Kind);
        Assert.AreEqual(50.0, avg.NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試 EvaluateAllFormulas(WorkbookReadData) 多載可對已讀取之工作簿 DOM 批次重算全部公式。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookReadDataWithFormulas_When_CallingEvaluateAllFormulasOverload_Then_ReturnsEvaluatedMap()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Dom", ws => ws
                .AddRow(12, 8)
                .Cell("C1", c => c.Formula("=A1+B1"))
                .Cell("D1", c => c.Formula("=C1*5")))
            .ToBytes();
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> map =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(wb);

        // Assert
        Assert.AreEqual(2, map.Count);
        Assert.AreEqual(20.0, map[("Dom", 1, 3)].NumberValue, 1e-9);
        Assert.AreEqual(100.0, map[("Dom", 1, 4)].NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試 ToReadValueType 與 FormatFormulaDisplayValue 之 Empty 分支應對應為 Empty 型別與 "0" 顯示文字。
    /// </summary>
    [TestMethod]
    public void Given_EmptyFormulaValueKind_When_MappingAndFormatting_Then_ReturnsEmptyTypeAndZeroDisplay()
    {
        // Arrange
        FormulaValue value = FormulaValue.Empty;

        // Act
        SpreadsheetReadValueType mapped = SpreadsheetFormulaEvaluator.ToReadValueType(value.Kind);
        string display = SpreadsheetFormulaEvaluator.FormatFormulaDisplayValue(value);

        // Assert
        Assert.AreEqual(SpreadsheetReadValueType.Empty, mapped);
        Assert.AreEqual("0", display);
    }

    /// <summary>
    /// 測試 ToReadValueType 與 FormatFormulaDisplayValue 之 Number 分支應對應為 Number 型別與不變文化格式字串。
    /// </summary>
    [TestMethod]
    public void Given_NumberFormulaValueKind_When_MappingAndFormatting_Then_ReturnsNumberTypeAndInvariantText()
    {
        // Arrange
        FormulaValue value = FormulaValue.FromNumber(123.45);

        // Act
        SpreadsheetReadValueType mapped = SpreadsheetFormulaEvaluator.ToReadValueType(value.Kind);
        string display = SpreadsheetFormulaEvaluator.FormatFormulaDisplayValue(value);

        // Assert
        Assert.AreEqual(SpreadsheetReadValueType.Number, mapped);
        Assert.AreEqual("123.45", display);
    }

    /// <summary>
    /// 測試 ToReadValueType 與 FormatFormulaDisplayValue 之 Text 分支應對應為 Text 型別並保留原字串。
    /// </summary>
    [TestMethod]
    public void Given_TextFormulaValueKind_When_MappingAndFormatting_Then_ReturnsTextTypeAndOriginalText()
    {
        // Arrange
        FormulaValue value = FormulaValue.FromText("Quarterly Total");

        // Act
        SpreadsheetReadValueType mapped = SpreadsheetFormulaEvaluator.ToReadValueType(value.Kind);
        string display = SpreadsheetFormulaEvaluator.FormatFormulaDisplayValue(value);

        // Assert
        Assert.AreEqual(SpreadsheetReadValueType.Text, mapped);
        Assert.AreEqual("Quarterly Total", display);
    }

    /// <summary>
    /// 測試 ToReadValueType 與 FormatFormulaDisplayValue 之 Boolean 分支應對應為 Boolean 型別並輸出 TRUE/FALSE。
    /// </summary>
    [TestMethod]
    public void Given_BooleanFormulaValueKind_When_MappingAndFormatting_Then_ReturnsBooleanTypeAndUppercaseBoolText()
    {
        // Arrange
        FormulaValue value = FormulaValue.FromBoolean(true);

        // Act
        SpreadsheetReadValueType mapped = SpreadsheetFormulaEvaluator.ToReadValueType(value.Kind);
        string display = SpreadsheetFormulaEvaluator.FormatFormulaDisplayValue(value);

        // Assert
        Assert.AreEqual(SpreadsheetReadValueType.Boolean, mapped);
        Assert.AreEqual("TRUE", display);
    }

    /// <summary>
    /// 測試 ToReadValueType 與 FormatFormulaDisplayValue 之 Error 分支應對應為 Error 型別並保留錯誤碼。
    /// </summary>
    [TestMethod]
    public void Given_ErrorFormulaValueKind_When_MappingAndFormatting_Then_ReturnsErrorTypeAndErrorCode()
    {
        // Arrange
        FormulaValue value = FormulaValue.FromError(FormulaValue.DivZeroError);

        // Act
        SpreadsheetReadValueType mapped = SpreadsheetFormulaEvaluator.ToReadValueType(value.Kind);
        string display = SpreadsheetFormulaEvaluator.FormatFormulaDisplayValue(value);

        // Assert
        Assert.AreEqual(SpreadsheetReadValueType.Error, mapped);
        Assert.AreEqual("#DIV/0!", display);
    }

    /// <summary>
    /// 測試 ToReadValueType 傳入未定義之 FormulaValueKind 列舉值時應拋出 ArgumentOutOfRangeException（Switch Default 防禦）。
    /// </summary>
    [TestMethod]
    public void Given_UndefinedFormulaValueKind_When_CallingToReadValueType_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var invalidKind = (FormulaValueKind)999;

        // Act
        Action act = () => SpreadsheetFormulaEvaluator.ToReadValueType(invalidKind);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region Part B: CreateWorkbook 自動計算快取與 calcPr

    /// <summary>
    /// 測試 CreateWorkbook().ToBytes() 建立含數值、跨表、引號工作表、字串、布林、#DIV/0! 與 #CIRC! 公式之工作簿時，
    /// 無需額外呼叫 EvaluateWorkbookFormulas 即自動寫入準確 &lt;v&gt; 快取、正確 t 屬性與 calcPr fullCalcOnLoad="1"，並通過 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_NewWorkbookWithNumericStringBoolErrorAndChainedFormulas_When_CallingToBytes_Then_AutoCalculatesCachedValuesSetsCalcPrAndPassesOpenXmlSdk()
    {
        // Arrange
        WorkbookBuilder builder = MorionDocument.CreateWorkbook()
            .AddSheet("Q1 Data", ws => ws
                .AddHeaderRow("Item", "Amount")
                .AddRow("Alpha", 120)
                .AddRow("Beta", 80))
            .AddSheet("Summary", ws => ws
                .Cell("A1", c => c.Formula("=SUM('Q1 Data'!B2:B3)"))
                .Cell("A2", c => c.Formula("=A1 * 1.1"))
                .Cell("A3", c => c.Formula("=UPPER('Q1 Data'!A2) & \"-OK\""))
                .Cell("A4", c => c.Formula("=A2 > 200"))
                .Cell("A5", c => c.Formula("=10 / 0"))
                .Cell("A6", c => c.Formula("=A6 + 1")));

        // Act
        byte[] xlsxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);
        XDocument workbookXml = ReadXmlEntry(xlsxBytes, "xl/workbook.xml");
        XDocument summaryXml = ReadXmlEntry(xlsxBytes, "xl/worksheets/sheet2.xml");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        WorksheetReadData summary = wb.GetSheet("Summary");
        Assert.IsTrue(summary.GetCell("A1")!.TryGetDouble(out double sumVal));
        Assert.AreEqual(200.0, sumVal, 1e-9);
        Assert.IsTrue(summary.GetCell("A2")!.TryGetDouble(out double chainedVal));
        Assert.AreEqual(220.0, chainedVal, 1e-9);
        Assert.AreEqual(SpreadsheetReadValueType.Text, summary.GetCell("A3")!.ValueType);
        Assert.AreEqual("ALPHA-OK", summary.GetCell("A3")!.AsString());
        Assert.AreEqual(SpreadsheetReadValueType.Boolean, summary.GetCell("A4")!.ValueType);
        Assert.IsTrue(summary.GetCell("A4")!.TryGetBoolean(out bool over200) && over200);
        Assert.AreEqual(SpreadsheetReadValueType.Error, summary.GetCell("A5")!.ValueType);
        Assert.AreEqual("#DIV/0!", summary.GetCell("A5")!.AsString());
        Assert.AreEqual(SpreadsheetReadValueType.Error, summary.GetCell("A6")!.ValueType);
        Assert.AreEqual("#CIRC!", summary.GetCell("A6")!.AsString());

        XElement? calcPr = workbookXml.Root?.Element(S + "calcPr");
        Assert.IsNotNull(calcPr);
        Assert.AreEqual("191029", (string?)calcPr.Attribute("calcId"));
        Assert.AreEqual("1", (string?)calcPr.Attribute("fullCalcOnLoad"));
        Assert.AreEqual("str", (string?)FindCellElement(summaryXml, "A3")?.Attribute("t"));
        Assert.AreEqual("b", (string?)FindCellElement(summaryXml, "A4")?.Attribute("t"));
        Assert.AreEqual("e", (string?)FindCellElement(summaryXml, "A5")?.Attribute("t"));
    }

    /// <summary>
    /// 測試 CreateWorkbook().ToTemplateBytes() 產生 .xltx 範本時，同樣自動計算公式快取並設定範本內容型別。
    /// </summary>
    [TestMethod]
    public void Given_NewWorkbookTemplateWithFormulas_When_CallingToTemplateBytes_Then_AutoCalculatesCachedValuesAndSetsTemplateContentType()
    {
        // Arrange
        WorkbookBuilder builder = MorionDocument.CreateWorkbook()
            .AddSheet("Calc", ws => ws
                .AddRow(25, 4)
                .Cell("C1", c => c.Formula("=A1*B1")));

        // Act
        byte[] xltxBytes = builder.ToTemplateBytes();
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xltxBytes);
        XDocument ctDoc = ReadXmlEntry(xltxBytes, "[Content_Types].xml");

        // Assert
        Assert.IsTrue(wb.GetSheet("Calc").GetCell("C1")!.TryGetDouble(out double prod));
        Assert.AreEqual(100.0, prod, 1e-9);
        Assert.IsTrue(ctDoc.ToString().Contains("spreadsheetml.template.main+xml", StringComparison.Ordinal));
    }

    #endregion

    #region Part C: WorkbookTemplateEditor 自動重算快取與 calcPr

    /// <summary>
    /// 測試使用 WorkbookTemplateEditor 僅修改輸入儲存格數值時，ToBytes() 應自動重算相依公式並消除過期 &lt;v&gt; 快取。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithExistingFormula_When_EditingInputCellViaTemplateEditor_Then_AutoRecalculatesStaleCacheOnToBytes()
    {
        // Arrange
        byte[] initial = MorionDocument.CreateWorkbook()
            .AddSheet("Budget", ws => ws
                .Cell("A1", c => c.Number(10))
                .Cell("B1", c => c.Number(20))
                .Cell("C1", c => c.Formula("=A1+B1"))
                .Cell("D1", c => c.Formula("=C1*2")))
            .ToBytes();

        // Act
        byte[] edited = MorionDocument.OpenWorkbookTemplate(initial)
            .SetCellValue("Budget", "A1", 50)
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);
        WorksheetReadData ws = MorionDocument.ReadWorkbook(edited).GetSheet("Budget");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(ws.GetCell("C1")!.TryGetDouble(out double c1));
        Assert.AreEqual(70.0, c1, 1e-9);
        Assert.IsTrue(ws.GetCell("D1")!.TryGetDouble(out double d1));
        Assert.AreEqual(140.0, d1, 1e-9);
    }

    /// <summary>
    /// 測試 WorkbookTemplateEditor 執行 AutofillRange 填滿公式後直接 ToBytes()，所有填滿儲存格皆具備準確計算結果而無須手動重算。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookTemplateEditor_When_AutofillingFormulasAndExporting_Then_AutoCalculatesAllAutofilledCellsWithoutExplicitEval()
    {
        // Arrange
        byte[] seed = MorionDocument.CreateWorkbook()
            .AddSheet("Calc", ws => ws
                .AddRow("Item", "Qty", "Subtotal", "Rate")
                .AddRow("A", 2, null, 15)
                .AddRow("B", 4)
                .AddRow("C", 6))
            .ToBytes();

        // Act
        byte[] filled = MorionDocument.OpenWorkbookTemplate(seed)
            .SetCellFormula("Calc", "C2", "=B2*$D$2")
            .AutofillRange("Calc", "C2", "C2:C4")
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(filled, OoxmlDocumentKind.Spreadsheet);
        WorksheetReadData ws = MorionDocument.ReadWorkbook(filled).GetSheet("Calc");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(30.0, ws.GetCell("C2")!.TryGetDouble(out double c2) ? c2 : -1, 1e-9);
        Assert.AreEqual(60.0, ws.GetCell("C3")!.TryGetDouble(out double c3) ? c3 : -1, 1e-9);
        Assert.AreEqual(90.0, ws.GetCell("C4")!.TryGetDouble(out double c4) ? c4 : -1, 1e-9);
    }

    /// <summary>
    /// 測試原工作簿缺少 calcPr 標籤時，WorkbookTemplateEditor 經由 ToTemplateBytes() 與 Save(path) 輸出後應自動補齊 calcPr fullCalcOnLoad="1" 與公式快取。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookMissingCalcPr_When_EditingViaTemplateEditorToTemplateBytesAndSave_Then_AutoCalculatesAndInjectsCalcPr()
    {
        // Arrange
        byte[] baseBytes = MorionDocument.CreateWorkbook()
            .AddSheet("Sheet1", ws => ws
                .Cell("A1", c => c.Number(15))
                .Cell("B1", c => c.Formula("=A1*4")))
            .ToBytes();
        byte[] stripped = MutateZipXml(baseBytes, "xl/workbook.xml", doc => doc.Root!.Element(S + "calcPr")?.Remove());
        string savedPath = Path.Combine(TempDir, "recalc_saved.xlsx");

        // Act
        WorkbookTemplateEditor editor = MorionDocument.OpenWorkbookTemplate(stripped).SetCellValue("Sheet1", "A1", 25);
        byte[] templateBytes = editor.ToTemplateBytes();
        editor.Save(savedPath);

        // Assert
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(File.ReadAllBytes(savedPath), OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(100.0, MorionDocument.ReadWorkbook(templateBytes).GetSheet("Sheet1").GetCell("B1")!.TryGetDouble(out double tmplVal) ? tmplVal : -1, 1e-9);
        Assert.AreEqual(100.0, MorionDocument.ReadWorkbook(savedPath).GetSheet("Sheet1").GetCell("B1")!.TryGetDouble(out double fileVal) ? fileVal : -1, 1e-9);
        Assert.AreEqual("1", (string?)ReadXmlEntry(templateBytes, "xl/workbook.xml").Root?.Element(S + "calcPr")?.Attribute("fullCalcOnLoad"));
        Assert.AreEqual("1", (string?)ReadXmlEntry(File.ReadAllBytes(savedPath), "xl/workbook.xml").Root?.Element(S + "calcPr")?.Attribute("fullCalcOnLoad"));
    }

    #endregion

    #region Part D: Spreadsheet-to-PDF 自動重算預覽

    /// <summary>
    /// 測試含未快取公式（移除所有 &lt;v&gt;）與貨幣/百分比格式及 DataBar 條件格式之工作簿轉 PDF 時，應自動求值並正確繪製計算數值與視覺化資料橫條。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithUncachedFormulasAndFormatting_When_ConvertingToPdf_Then_RendersComputedValuesAndConditionalFormatting()
    {
        // Arrange
        byte[] built = MorionDocument.CreateWorkbook()
            .AddSheet("Report", ws => ws
                .AddHeaderRow("Item", "Amount", "Share", "Label", "Over200")
                .AddRow("Alpha", 120, null, null, null)
                .AddRow("Beta", 180, null, null, null)
                .Cell("A4", c => c.Text("Total"))
                .Cell("B4", c => c.Formula("=SUM(B2:B3)").NumberFormat("$#,##0.00"))
                .Cell("C2", c => c.Formula("=B2/B4").NumberFormat("0.0%"))
                .Cell("D2", c => c.Formula("=UPPER(A2) & \"_TAG\""))
                .Cell("E2", c => c.Formula("=B4 > 200"))
                .AddConditionalFormatting("B2:B4", cf => cf.DataBar("0F6CBD")))
            .ToBytes();
        byte[] uncachedXlsx = StripAllFormulaCachedValues(built);

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(uncachedXlsx);
        using PdfReaderDocument doc = MorionDocument.OpenPdf(pdfBytes);
        PdfReaderPage page1 = doc.GetPage(1);
        string text = page1.ExtractText();
        PdfStream contentStm = (PdfStream)doc.Resolve(page1.PageDict.GetRef("Contents"))!;
        string ops = Encoding.Latin1.GetString(doc.GetStreamBytes(contentStm));

        // Assert
        StringAssert.Contains(text, "$300.00", StringComparison.Ordinal);
        StringAssert.Contains(text, "40.0%", StringComparison.Ordinal);
        StringAssert.Contains(text, "ALPHA_TAG", StringComparison.Ordinal);
        StringAssert.Contains(text, "TRUE", StringComparison.Ordinal);
        StringAssert.Contains(ops, "/GS2 gs", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試工作簿公式帶有過期錯誤快取（例如 999999）時，SaveAsPdf 應忽略過期快取並自動計算跨表引號工作表之真實總和。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithStaleFormulaCaches_When_SavingAsPdf_Then_OverridesStaleCachesWithRealComputedValues()
    {
        // Arrange
        byte[] built = MorionDocument.CreateWorkbook()
            .AddSheet("Q1 Data", ws => ws
                .AddHeaderRow("Region", "Sales")
                .AddRow("North", 200)
                .AddRow("South", 250))
            .AddSheet("Overview", ws => ws
                .AddHeaderRow("Metric", "Total")
                .Cell("A2", c => c.Text("Combined"))
                .Cell("B2", c => c.Formula("=SUM('Q1 Data'!B2:B3)")))
            .ToBytes();
        byte[] staleXlsx = MutateZipXml(built, "xl/worksheets/sheet2.xml", doc =>
        {
            XElement b2 = FindCellElement(doc, "B2")!;
            b2.Element(S + "v")!.Value = "999999";
        });
        string xlsxPath = Path.Combine(TempDir, "stale.xlsx");
        string pdfPath = Path.Combine(TempDir, "stale.pdf");
        File.WriteAllBytes(xlsxPath, staleXlsx);

        // Act
        MorionDocument.SaveAsPdf(xlsxPath, pdfPath);
        string extractedText = MorionDocument.ExtractPdfText(pdfPath);

        // Assert
        StringAssert.Contains(extractedText, "450", StringComparison.Ordinal);
        Assert.IsFalse(extractedText.Contains("999999", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試試算表含 Excel 共用公式（&lt;f t="shared" si="0"&gt;）且缺少快取時，轉 PDF 應自動展開位移公式並渲染全部計算值。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithUncachedSharedFormulas_When_ConvertingToPdf_Then_ExpandsAndRendersComputedValues()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Shared", ws => ws
                .AddHeaderRow("Item", "Qty", "Total")
                .AddRow("A", 3, 0)
                .AddRow("B", 7, 0))
            .ToBytes();
        byte[] withShared = MutateZipXml(baseXlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XElement c2 = FindCellElement(doc, "C2")!;
            c2.RemoveNodes();
            c2.Add(new XElement(S + "f", new XAttribute("t", "shared"), new XAttribute("ref", "C2:C3"), new XAttribute("si", "0"), "B2*10"));
            XElement c3 = FindCellElement(doc, "C3")!;
            c3.RemoveNodes();
            c3.Add(new XElement(S + "f", new XAttribute("t", "shared"), new XAttribute("si", "0")));
        });

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(withShared);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(text, "30", StringComparison.Ordinal);
        StringAssert.Contains(text, "70", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試試算表同時包含已快取之外部未內建函式與未快取之無效函式時，轉 PDF 應保留前者外部快取並對後者輸出 #NAME?。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithCachedUnknownFunctionAndUncachedUnknownFunction_When_ConvertingToPdf_Then_PreservesExternalCacheAndShowsNameErrorForUncached()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("ExtFn", ws => ws
                .AddHeaderRow("Case", "Result")
                .AddRow("CachedExternal", 0)
                .AddRow("UncachedUnknown", 0))
            .ToBytes();
        byte[] mutated = MutateZipXml(baseXlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XElement b2 = FindCellElement(doc, "B2")!;
            b2.RemoveNodes();
            b2.Add(new XElement(S + "f", "CUSTOM_EXT_RATE(0.05,12,-1000)"), new XElement(S + "v", "112.83"));
            XElement b3 = FindCellElement(doc, "B3")!;
            b3.RemoveNodes();
            b3.Add(new XElement(S + "f", "NONEXISTENT_FN(1)"));
        });

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(mutated);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(text, "112.83", StringComparison.Ordinal);
        StringAssert.Contains(text, "#NAME?", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 WorkbookTemplateEditor.Save(Stream) 寫入串流時亦自動計算最新公式快取。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookTemplateEditor_When_SavingToStreamAfterUpdatingInputs_Then_WritesRecalculatedFormulaCache()
    {
        // Arrange
        byte[] seed = MorionDocument.CreateWorkbook()
            .AddSheet("StreamCalc", ws => ws
                .Cell("A1", c => c.Number(5))
                .Cell("B1", c => c.Formula("=A1*10")))
            .ToBytes();
        using var outStream = new MemoryStream();

        // Act
        MorionDocument.OpenWorkbookTemplate(seed)
            .SetCellValue("StreamCalc", "A1", 9)
            .Save(outStream);
        WorksheetReadData ws = MorionDocument.ReadWorkbook(outStream.ToArray()).GetSheet("StreamCalc");

        // Assert
        Assert.IsTrue(ws.GetCell("B1")!.TryGetDouble(out double b1));
        Assert.AreEqual(90.0, b1, 1e-9);
    }

    #endregion

    #region Part E: 公式求值邊界語義稽核

    /// <summary>
    /// 測試一元正負號（含 -3^2 與 0-3^2 優先權差異、對文字套用一元 +、-0 正規化）與百分比後綴 (10%、-10%、(10+5)%) 求值正確。
    /// </summary>
    [TestMethod]
    public void Given_UnaryOperatorsPercentagesAndNegativeZero_When_EvaluatingInMemory_Then_FollowsExcelPrecedenceAndNormalizesZero()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Unary",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "10", NumericValue: 10.0),
                new(2, 1, SpreadsheetReadValueType.Text, "Label"),
                new(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=-A1"),
                new(2, 2, SpreadsheetReadValueType.Empty, null, Formula: "=+A1"),
                new(3, 2, SpreadsheetReadValueType.Empty, null, Formula: "=--5"),
                new(4, 2, SpreadsheetReadValueType.Empty, null, Formula: "=-3^2"),
                new(5, 2, SpreadsheetReadValueType.Empty, null, Formula: "=0-3^2"),
                new(6, 2, SpreadsheetReadValueType.Empty, null, Formula: "=+A2"),
                new(7, 2, SpreadsheetReadValueType.Empty, null, Formula: "=-0"),
                new(8, 2, SpreadsheetReadValueType.Empty, null, Formula: "=10%"),
                new(9, 2, SpreadsheetReadValueType.Empty, null, Formula: "=200 * 10%"),
                new(10, 2, SpreadsheetReadValueType.Empty, null, Formula: "=-10%"),
                new(11, 2, SpreadsheetReadValueType.Empty, null, Formula: "=(10 + 5)%")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> res =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(-10.0, res[("Unary", 1, 2)].NumberValue, 1e-9);
        Assert.AreEqual(10.0, res[("Unary", 2, 2)].NumberValue, 1e-9);
        Assert.AreEqual(5.0, res[("Unary", 3, 2)].NumberValue, 1e-9);
        Assert.AreEqual(9.0, res[("Unary", 4, 2)].NumberValue, 1e-9);
        Assert.AreEqual(-9.0, res[("Unary", 5, 2)].NumberValue, 1e-9);
        Assert.AreEqual("Label", res[("Unary", 6, 2)].TextValue);
        Assert.AreEqual("0", res[("Unary", 7, 2)].AsString());
        Assert.AreEqual(0.1, res[("Unary", 8, 2)].NumberValue, 1e-9);
        Assert.AreEqual(20.0, res[("Unary", 9, 2)].NumberValue, 1e-9);
        Assert.AreEqual(-0.1, res[("Unary", 10, 2)].NumberValue, 1e-9);
        Assert.AreEqual(0.15, res[("Unary", 11, 2)].NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試含空白與逸出單引號之工作表名稱（'Q1 Data'!A1 與 'Bob''s Sheet'!B2）在單格與範圍參照中皆能正確解析。
    /// </summary>
    [TestMethod]
    public void Given_QuotedSheetNamesWithSpacesAndApostrophes_When_EvaluatingInMemory_Then_ResolvesCrossSheetCellsAndRanges()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Q1 Data",
            [
                new(1, 1, SpreadsheetReadValueType.Number, "100", NumericValue: 100.0),
                new(2, 1, SpreadsheetReadValueType.Number, "150", NumericValue: 150.0),
                new(3, 1, SpreadsheetReadValueType.Number, "250", NumericValue: 250.0)
            ]),
            new("Bob's Sheet",
            [
                new(2, 2, SpreadsheetReadValueType.Number, "42", NumericValue: 42.0)
            ]),
            new("Summary",
            [
                new(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "='Q1 Data'!A1 + 'Bob''s Sheet'!B2"),
                new(2, 1, SpreadsheetReadValueType.Empty, null, Formula: "=SUM('Q1 Data'!A1:A3)")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> res =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(142.0, res[("Summary", 1, 1)].NumberValue, 1e-9);
        Assert.AreEqual(500.0, res[("Summary", 2, 1)].NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試全部核心稽核函式（SUM/AVERAGE/MIN/MAX/COUNT/COUNTA/IF/IFERROR/ROUND/SUMIF/COUNTIF/VLOOKUP/INDEX/MATCH）、
    /// 字串與布林輸出及 #DIV/0!、#CIRC! 錯誤回報在記憶體求值引擎下完全一致。
    /// </summary>
    [TestMethod]
    public void Given_AllAuditedCoreFunctionsAndErrorConditions_When_EvaluatingInMemory_Then_MatchesExcelSemantics()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new("Audit",
            [
                new(1, 1, SpreadsheetReadValueType.Text, "SKU-1"),
                new(1, 2, SpreadsheetReadValueType.Number, "10", NumericValue: 10.0),
                new(2, 1, SpreadsheetReadValueType.Text, "SKU-2"),
                new(2, 2, SpreadsheetReadValueType.Number, "25", NumericValue: 25.0),
                new(3, 1, SpreadsheetReadValueType.Text, "SKU-3"),
                new(3, 2, SpreadsheetReadValueType.Number, "40", NumericValue: 40.0),
                new(4, 1, SpreadsheetReadValueType.Text, "Note"),
                new(4, 2, SpreadsheetReadValueType.Text, "TextOnly"),
                new(1, 4, SpreadsheetReadValueType.Empty, null, Formula: "=SUM(B1:B4)"),
                new(2, 4, SpreadsheetReadValueType.Empty, null, Formula: "=AVERAGE(B1:B4)"),
                new(3, 4, SpreadsheetReadValueType.Empty, null, Formula: "=MIN(B1:B4)"),
                new(4, 4, SpreadsheetReadValueType.Empty, null, Formula: "=MAX(B1:B4)"),
                new(5, 4, SpreadsheetReadValueType.Empty, null, Formula: "=COUNT(B1:B4)"),
                new(6, 4, SpreadsheetReadValueType.Empty, null, Formula: "=COUNTA(B1:B4)"),
                new(7, 4, SpreadsheetReadValueType.Empty, null, Formula: "=IF(D1>50, \"High\", \"Low\")"),
                new(8, 4, SpreadsheetReadValueType.Empty, null, Formula: "=IFERROR(10/0, -1)"),
                new(9, 4, SpreadsheetReadValueType.Empty, null, Formula: "=ROUND(2.345, 2)"),
                new(10, 4, SpreadsheetReadValueType.Empty, null, Formula: "=SUMIF(B1:B3, \">=25\")"),
                new(11, 4, SpreadsheetReadValueType.Empty, null, Formula: "=COUNTIF(A1:A3, \"SKU-*\")"),
                new(12, 4, SpreadsheetReadValueType.Empty, null, Formula: "=VLOOKUP(\"SKU-2\", A1:B3, 2, FALSE)"),
                new(13, 4, SpreadsheetReadValueType.Empty, null, Formula: "=INDEX(B1:B3, MATCH(\"SKU-3\", A1:A3, 0))"),
                new(14, 4, SpreadsheetReadValueType.Empty, null, Formula: "=D1 = 75"),
                new(15, 4, SpreadsheetReadValueType.Empty, null, Formula: "=1 / 0"),
                new(16, 4, SpreadsheetReadValueType.Empty, null, Formula: "=D16 + 1")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> res =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(75.0, res[("Audit", 1, 4)].NumberValue, 1e-9);
        Assert.AreEqual(25.0, res[("Audit", 2, 4)].NumberValue, 1e-9);
        Assert.AreEqual(10.0, res[("Audit", 3, 4)].NumberValue, 1e-9);
        Assert.AreEqual(40.0, res[("Audit", 4, 4)].NumberValue, 1e-9);
        Assert.AreEqual(3.0, res[("Audit", 5, 4)].NumberValue, 1e-9);
        Assert.AreEqual(4.0, res[("Audit", 6, 4)].NumberValue, 1e-9);
        Assert.AreEqual("High", res[("Audit", 7, 4)].TextValue);
        Assert.AreEqual(-1.0, res[("Audit", 8, 4)].NumberValue, 1e-9);
        Assert.AreEqual(2.35, res[("Audit", 9, 4)].NumberValue, 1e-9);
        Assert.AreEqual(65.0, res[("Audit", 10, 4)].NumberValue, 1e-9);
        Assert.AreEqual(3.0, res[("Audit", 11, 4)].NumberValue, 1e-9);
        Assert.AreEqual(25.0, res[("Audit", 12, 4)].NumberValue, 1e-9);
        Assert.AreEqual(40.0, res[("Audit", 13, 4)].NumberValue, 1e-9);
        Assert.AreEqual(FormulaValueKind.Boolean, res[("Audit", 14, 4)].Kind);
        Assert.IsTrue(res[("Audit", 14, 4)].BooleanValue);
        Assert.AreEqual(FormulaValue.DivZeroError, res[("Audit", 15, 4)].ErrorCode);
        Assert.AreEqual(FormulaValue.CircularRefError, res[("Audit", 16, 4)].ErrorCode);
    }

    #endregion

    private static XDocument ReadXmlEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? entry = zip.GetEntry(entryPath);
        Assert.IsNotNull(entry, $"Missing ZIP entry '{entryPath}'.");
        using Stream s = entry.Open();
        return OoxmlXmlSecurity.LoadSecureXDocument(s);
    }

    private static XElement? FindCellElement(XDocument wsDoc, string cellRef) =>
        wsDoc.Descendants(S + "c")
            .FirstOrDefault(c => string.Equals((string?)c.Attribute("r"), cellRef, StringComparison.OrdinalIgnoreCase));

    private static byte[] StripAllFormulaCachedValues(byte[] xlsxBytes) =>
        MutateZipXml(xlsxBytes, "xl/worksheets/sheet1.xml", doc =>
        {
            foreach (XElement c in doc.Descendants(S + "c"))
            {
                if (c.Element(S + "f") is not null)
                {
                    c.Element(S + "v")?.Remove();
                    c.Attribute("t")?.Remove();
                }
            }
        });

    private static byte[] MutateZipXml(byte[] zipBytes, string targetEntryPath, Action<XDocument> mutate)
    {
        using var inMs = new MemoryStream(zipBytes, writable: false);
        using var inZip = new ZipArchive(inMs, ZipArchiveMode.Read);
        using var outMs = new MemoryStream();
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry src in inZip.Entries)
            {
                ZipArchiveEntry dst = outZip.CreateEntry(src.FullName, CompressionLevel.Optimal);
                dst.LastWriteTime = OoxmlTestFixtures.FixedUtc;

                if (string.Equals(src.FullName.Replace('\\', '/'), targetEntryPath, StringComparison.OrdinalIgnoreCase))
                {
                    XDocument doc;
                    using (Stream s = src.Open()) doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                    mutate(doc);
                    using Stream dstStream = dst.Open();
                    using var writer = XmlWriter.Create(dstStream, new XmlWriterSettings
                    {
                        Encoding = Utf8NoBom,
                        Indent = false,
                        OmitXmlDeclaration = false,
                        CloseOutput = false
                    });
                    doc.Save(writer);
                }
                else
                {
                    using Stream s = src.Open();
                    using Stream d = dst.Open();
                    s.CopyTo(d);
                }
            }
        }

        return outMs.ToArray();
    }
}
