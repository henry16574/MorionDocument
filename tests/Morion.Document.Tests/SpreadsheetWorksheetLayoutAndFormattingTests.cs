using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document</c> Excel 工作表版面與格式功能：公式函式型錄 (<see cref="SpreadsheetFormulaCatalog"/>)、
/// 欄寬／列高讀寫、7 種條件格式規則 (<see cref="SpreadsheetConditionalFormatKind"/> + <c>&lt;dxfs&gt;</c>) 往返與
/// 填滿控點自動填滿 (<see cref="WorkbookTemplateEditor.AutofillRange"/>)，全數通過 OpenXmlValidator 零錯誤驗證。
/// </summary>
[TestClass]
public sealed class SpreadsheetWorksheetLayoutAndFormattingTests
{
    private static readonly string[] ExpectedCoreSumMatches = ["SUM", "SUMIF"];
    private static readonly string[] ExpectedRoundMatches = ["ROUND", "ROUNDDOWN", "ROUNDUP"];

    /// <summary>
    /// 測試 SpreadsheetFormulaCatalog.AllFunctions 涵蓋全部原始 33 個核心求值函式與完整擴充型錄、依名稱排序且中繼資料完整。
    /// </summary>
    [TestMethod]
    public void Given_FormulaCatalog_When_ReadingAllFunctions_Then_ContainsAll33SortedFunctionsWithMetadata()
    {
        // Arrange
        string[] coreExpectedNames =
        [
            "ABS", "AND", "AVERAGE", "CONCAT", "CONCATENATE", "COUNT", "COUNTA", "COUNTIF",
            "FALSE", "IF", "IFERROR", "IFS", "INDEX", "LEFT", "LEN", "LOWER", "MATCH", "MAX",
            "MID", "MIN", "NOT", "OR", "RIGHT", "ROUND", "ROUNDDOWN", "ROUNDUP", "SUM", "SUMIF",
            "TRIM", "TRUE", "UPPER", "VLOOKUP", "XLOOKUP"
        ];

        // Act
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> all = SpreadsheetFormulaCatalog.AllFunctions;
        HashSet<string> nameSet = all.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

        // Assert
        Assert.IsTrue(all.Count >= 460);
        Assert.IsTrue(coreExpectedNames.All(nameSet.Contains));
        for (int i = 1; i < all.Count; i++)
        {
            Assert.IsTrue(string.CompareOrdinal(all[i - 1].Name, all[i].Name) < 0);
        }

        Assert.IsTrue(all.All(f => !string.IsNullOrWhiteSpace(f.Signature) &&
                                   !string.IsNullOrWhiteSpace(f.Category) &&
                                   !string.IsNullOrWhiteSpace(f.Description)));
    }

    /// <summary>
    /// 測試 SpreadsheetFormulaCatalog.Search 支援不分大小寫前綴比對、自動忽略前導 '=' 及空字串回傳全部函式。
    /// </summary>
    [TestMethod]
    public void Given_PrefixQueries_When_SearchingFormulaCatalog_Then_ReturnsMatchingFunctionsDeterministically()
    {
        // Arrange
        const string sumQuery = "=sum";
        const string roundQuery = "ROUND";

        // Act
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> sumMatches = SpreadsheetFormulaCatalog.Search(sumQuery);
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> roundMatches = SpreadsheetFormulaCatalog.Search(roundQuery);
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> allMatches = SpreadsheetFormulaCatalog.Search("   ");
        IReadOnlyList<SpreadsheetFormulaFunctionInfo> noMatches = SpreadsheetFormulaCatalog.Search("NONEXISTENT");

        // Assert
        string[] sumNames = sumMatches.Select(f => f.Name).ToArray();
        Assert.IsTrue(ExpectedCoreSumMatches.All(n => sumNames.Contains(n, StringComparer.Ordinal)));
        Assert.IsTrue(sumNames.All(n => n.StartsWith("SUM", StringComparison.OrdinalIgnoreCase)));
        CollectionAssert.AreEqual(ExpectedRoundMatches, roundMatches.Select(f => f.Name).ToArray());
        Assert.AreEqual(SpreadsheetFormulaCatalog.AllFunctions.Count, allMatches.Count);
        Assert.AreEqual(0, noMatches.Count);
    }

    /// <summary>
    /// 測試 SpreadsheetFormulaCatalog.TryGet 可 O(1) 精準查詢已知函式並對未知名稱回傳 false。
    /// </summary>
    [TestMethod]
    public void Given_KnownAndUnknownFunctionNames_When_CallingTryGet_Then_ReturnsExpectedResult()
    {
        // Arrange
        const string known = "xlookup";
        const string unknown = "UNKNOWN_FN";

        // Act
        bool foundKnown = SpreadsheetFormulaCatalog.TryGet(known, out SpreadsheetFormulaFunctionInfo? info);
        bool foundUnknown = SpreadsheetFormulaCatalog.TryGet(unknown, out SpreadsheetFormulaFunctionInfo? missing);

        // Assert
        Assert.IsTrue(foundKnown);
        Assert.IsNotNull(info);
        Assert.AreEqual("XLOOKUP", info.Name);
        Assert.AreEqual("Lookup", info.Category);
        Assert.IsFalse(foundUnknown);
        Assert.IsNull(missing);
    }

    /// <summary>
    /// 測試透過 WorkbookTemplateEditor 設定欄寬與列高（含空列列高）後，可經由 WorkbookReader 精準讀回且通過 OpenXmlValidator。
    /// </summary>
    [TestMethod]
    public void Given_Workbook_When_SettingColumnWidthsAndRowHeights_Then_RoundTripsViaWorkbookReader()
    {
        // Arrange
        byte[] xlsx = CreateBaseWorkbook();

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(xlsx)
            .SetColumnWidth("Sales", "A", 22.5)
            .SetColumnWidth("Sales", col1Based: 3, width: 16.0)
            .SetRowHeight("Sales", 1, 28.5)
            .SetRowHeight("Sales", 6, 36.0)
            .ToBytes();

        // Assert
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet);
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(22.5, ws.ColumnWidths[1], 0.01);
        Assert.AreEqual(16.0, ws.ColumnWidths[3], 0.01);
        Assert.AreEqual(28.5, ws.RowHeights[1], 0.01);
        Assert.AreEqual(36.0, ws.RowHeights[6], 0.01);
    }

    /// <summary>
    /// 測試對既有欄寬範圍 (A:D) 中段 (B:C) 覆寫新欄寬時，應正確拆分不重疊且保持相鄰欄寬不變。
    /// </summary>
    [TestMethod]
    public void Given_ExistingWideColumnSpan_When_OverridingInnerColumns_Then_SplitsColumnMetadataCleanly()
    {
        // Arrange
        byte[] xlsx = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .SetColumnWidth("Sales", "A:D", 14.0)
            .ToBytes();

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(xlsx)
            .SetColumnWidth("Sales", "B:C", 26.0)
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(14.0, ws.ColumnWidths[1], 0.01);
        Assert.AreEqual(26.0, ws.ColumnWidths[2], 0.01);
        Assert.AreEqual(26.0, ws.ColumnWidths[3], 0.01);
        Assert.AreEqual(14.0, ws.ColumnWidths[4], 0.01);
    }

    /// <summary>
    /// 測試條件格式分支 1：CellIsGreaterThan 規則寫入 conditionalFormatting 與 dxfs 後可完整讀回且通過 Schema 驗證。
    /// </summary>
    [TestMethod]
    public void Given_CellIsGreaterThanRule_When_AddConditionalFormatRule_Then_RoundTripsWithDxfColors()
    {
        // Arrange
        var rule = new SpreadsheetConditionalFormatRule(
            "cf-1", "B2:B10", SpreadsheetConditionalFormatKind.CellIsGreaterThan, "100", null, "#DFF6DD", "#107C10");

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .AddConditionalFormatRule("Sales", rule)
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(1, ws.ConditionalFormats.Count);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.CellIsGreaterThan, ws.ConditionalFormats[0].Kind);
        Assert.AreEqual("B2:B10", ws.ConditionalFormats[0].RangeA1);
        Assert.AreEqual("100", ws.ConditionalFormats[0].Formula1);
        Assert.AreEqual("#DFF6DD", ws.ConditionalFormats[0].FillColorHex);
        Assert.AreEqual("#107C10", ws.ConditionalFormats[0].FontColorHex);
    }

    /// <summary>
    /// 測試條件格式分支 2：CellIsLessThan 規則往返與 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_CellIsLessThanRule_When_AddConditionalFormatRule_Then_RoundTripsCleanly()
    {
        // Arrange
        var rule = new SpreadsheetConditionalFormatRule(
            "cf-lt", "B2:B10", SpreadsheetConditionalFormatKind.CellIsLessThan, "50", null, "#FDE7E9", "#C50F1F");

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .AddConditionalFormatRule("Sales", rule)
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.CellIsLessThan, ws.ConditionalFormats[0].Kind);
        Assert.AreEqual("50", ws.ConditionalFormats[0].Formula1);
        Assert.AreEqual("#FDE7E9", ws.ConditionalFormats[0].FillColorHex);
    }

    /// <summary>
    /// 測試條件格式分支 3：CellIsEqual 規則往返與 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_CellIsEqualRule_When_AddConditionalFormatRule_Then_RoundTripsCleanly()
    {
        // Arrange
        var rule = new SpreadsheetConditionalFormatRule(
            "cf-eq", "B2:B10", SpreadsheetConditionalFormatKind.CellIsEqual, "0", null, "#FFF4CE", "#7A6400");

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .AddConditionalFormatRule("Sales", rule)
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.CellIsEqual, ws.ConditionalFormats[0].Kind);
        Assert.AreEqual("0", ws.ConditionalFormats[0].Formula1);
    }

    /// <summary>
    /// 測試條件格式分支 4：CellIsBetween 雙界線規則往返與 OpenXmlValidator 零錯誤。
    /// </summary>
    [TestMethod]
    public void Given_CellIsBetweenRule_When_AddConditionalFormatRule_Then_RoundTripsBothBounds()
    {
        // Arrange
        var rule = new SpreadsheetConditionalFormatRule(
            "cf-btw", "B2:B10", SpreadsheetConditionalFormatKind.CellIsBetween, "10", "50", "#EBF3FC", "#0F6CBD");

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .AddConditionalFormatRule("Sales", rule)
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.CellIsBetween, ws.ConditionalFormats[0].Kind);
        Assert.AreEqual("10", ws.ConditionalFormats[0].Formula1);
        Assert.AreEqual("50", ws.ConditionalFormats[0].Formula2);
    }

    /// <summary>
    /// 測試條件格式分支 5：ContainsText 規則輸出合法 text 屬性與 SEARCH 公式並完整往返。
    /// </summary>
    [TestMethod]
    public void Given_ContainsTextRule_When_AddConditionalFormatRule_Then_RoundTripsSearchTextAndPassesSchema()
    {
        // Arrange
        var rule = new SpreadsheetConditionalFormatRule(
            "cf-txt", "A2:A10", SpreadsheetConditionalFormatKind.ContainsText, "Urgent", null, "#FDE7E9", "#A4262C");

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .AddConditionalFormatRule("Sales", rule)
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.ContainsText, ws.ConditionalFormats[0].Kind);
        Assert.AreEqual("Urgent", ws.ConditionalFormats[0].Formula1);
        Assert.AreEqual("#FDE7E9", ws.ConditionalFormats[0].FillColorHex);
        Assert.AreEqual("#A4262C", ws.ConditionalFormats[0].FontColorHex);
    }

    /// <summary>
    /// 測試條件格式分支 6：DataBar 規則輸出合法 dataBar 元素並完整往返色碼。
    /// </summary>
    [TestMethod]
    public void Given_DataBarRule_When_AddConditionalFormatRule_Then_RoundTripsBarColor()
    {
        // Arrange
        var rule = new SpreadsheetConditionalFormatRule(
            "cf-bar", "C2:C10", SpreadsheetConditionalFormatKind.DataBar, null, null, "#0F6CBD", string.Empty);

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .AddConditionalFormatRule("Sales", rule)
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.DataBar, ws.ConditionalFormats[0].Kind);
        Assert.AreEqual("#0F6CBD", ws.ConditionalFormats[0].FillColorHex);
    }

    /// <summary>
    /// 測試條件格式分支 7：ColorScale 規則（含雙色階與三色階中點色）完整往返並通過 Schema 驗證。
    /// </summary>
    [TestMethod]
    public void Given_TwoAndThreeStopColorScaleRules_When_SetConditionalFormatRules_Then_RoundTripsGradientColors()
    {
        // Arrange
        IReadOnlyList<SpreadsheetConditionalFormatRule> rules =
        [
            new("cf-1", "B2:B10", SpreadsheetConditionalFormatKind.ColorScale, null, null, "#F8696B", "#63BE7B"),
            new("cf-2", "C2:C10", SpreadsheetConditionalFormatKind.ColorScale, "#FFEB84", null, "#F8696B", "#63BE7B")
        ];

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .SetConditionalFormatRules("Sales", rules)
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(updated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(2, ws.ConditionalFormats.Count);
        Assert.AreEqual("#F8696B", ws.ConditionalFormats[0].FillColorHex);
        Assert.AreEqual("#63BE7B", ws.ConditionalFormats[0].FontColorHex);
        Assert.IsNull(ws.ConditionalFormats[0].Formula1);
        Assert.AreEqual("#FFEB84", ws.ConditionalFormats[1].Formula1);
    }

    /// <summary>
    /// 測試移除單筆條件格式規則後僅刪除目標規則，其餘規則保持不變。
    /// </summary>
    [TestMethod]
    public void Given_TwoConditionalFormatRules_When_RemoveConditionalFormatRule_Then_RemovesOnlyTargetRule()
    {
        // Arrange
        byte[] seeded = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook())
            .SetConditionalFormatRules("Sales",
            [
                new("cf-1", "B2:B10", SpreadsheetConditionalFormatKind.CellIsGreaterThan, "10", null, "#DFF6DD", "#107C10"),
                new("cf-2", "C2:C10", SpreadsheetConditionalFormatKind.DataBar, null, null, "#0F6CBD", string.Empty)
            ])
            .ToBytes();

        // Act
        byte[] updated = MorionDocument.OpenWorkbookTemplate(seeded)
            .RemoveConditionalFormatRule("Sales", "cf-1")
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(updated).GetSheet("Sales");
        Assert.AreEqual(1, ws.ConditionalFormats.Count);
        Assert.AreEqual(SpreadsheetConditionalFormatKind.DataBar, ws.ConditionalFormats[0].Kind);
    }

    /// <summary>
    /// 測試 AutofillRange 針對整數與小數數值等差數列向下填滿時，精確延續公差且無二進位浮點誤差。
    /// </summary>
    [TestMethod]
    public void Given_NumericArithmeticSeries_When_AutofillRangeDownward_Then_ContinuesExactProgression()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Series", ws => ws
                .AddRow(10, 0.1)
                .AddRow(20, 0.2))
            .ToBytes();

        // Act
        byte[] filled = MorionDocument.OpenWorkbookTemplate(xlsx)
            .AutofillRange("Series", "A1:B2", "A1:B5")
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(filled).GetSheet("Series");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(filled, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(30.0, ws.GetCell("A3")!.TryGetDouble(out double a3) ? a3 : -1, 1e-9);
        Assert.AreEqual(40.0, ws.GetCell("A4")!.TryGetDouble(out double a4) ? a4 : -1, 1e-9);
        Assert.AreEqual(50.0, ws.GetCell("A5")!.TryGetDouble(out double a5) ? a5 : -1, 1e-9);
        Assert.AreEqual("0.3", ws.GetCell("B3")!.AsString());
        Assert.AreEqual("0.4", ws.GetCell("B4")!.AsString());
        Assert.AreEqual("0.5", ws.GetCell("B5")!.AsString());
    }

    /// <summary>
    /// 測試 AutofillRange 針對文字樣式循環填滿時，依序重複來源文字並繼承來源儲存格樣式。
    /// </summary>
    [TestMethod]
    public void Given_RepeatingTextPattern_When_AutofillRangeDownward_Then_CyclesTextValuesAndStyles()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("TextFill", ws => ws
                .AddRow("North")
                .AddRow("South"))
            .ToBytes();

        // Act
        byte[] filled = MorionDocument.OpenWorkbookTemplate(xlsx)
            .StyleRange("TextFill", "A1:A2", new SpreadsheetRangeStyleOptions { Bold = true })
            .AutofillRange("TextFill", "A1:A2", "A1:A6")
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(filled).GetSheet("TextFill");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(filled, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual("North", ws.GetCell("A3")!.AsString());
        Assert.AreEqual("South", ws.GetCell("A4")!.AsString());
        Assert.AreEqual("North", ws.GetCell("A5")!.AsString());
        Assert.AreEqual("South", ws.GetCell("A6")!.AsString());
        Assert.AreEqual(ws.GetCell("A1")!.StyleIndex, ws.GetCell("A5")!.StyleIndex);
    }

    /// <summary>
    /// 測試 AutofillRange 針對混合相對／絕對公式向下填滿時，透過 A1FormulaReferenceRewriter 精準平移相對座標並鎖定 $ 絕對座標。
    /// </summary>
    [TestMethod]
    public void Given_MixedRelativeAndAbsoluteFormula_When_AutofillRangeDownward_Then_ShiftsRelativeAndEvaluatesCorrectly()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Calc", ws => ws
                .AddRow("Item", "Qty", "Subtotal", "Rate")
                .AddRow("A", 2, null, 15)
                .AddRow("B", 4)
                .AddRow("C", 6))
            .ToBytes();
        byte[] seeded = MorionDocument.OpenWorkbookTemplate(xlsx)
            .SetCellFormula("Calc", "C2", "=B2*$D$2")
            .ToBytes();

        // Act
        byte[] filled = MorionDocument.OpenWorkbookTemplate(seeded)
            .AutofillRange("Calc", "C2", "C2:C4")
            .ToBytes();
        byte[] evaluated = MorionDocument.EvaluateWorkbookFormulas(filled);

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(evaluated).GetSheet("Calc");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(evaluated, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual("B3*$D$2", ws.GetCell("C3")!.Formula);
        Assert.AreEqual("B4*$D$2", ws.GetCell("C4")!.Formula);
        Assert.AreEqual(60.0, ws.GetCell("C3")!.TryGetDouble(out double c3) ? c3 : -1, 1e-9);
        Assert.AreEqual(90.0, ws.GetCell("C4")!.TryGetDouble(out double c4) ? c4 : -1, 1e-9);
    }

    /// <summary>
    /// 測試 AutofillRange 向右水平填滿數值等差數列與公式時，正確沿欄方向平移參照並延續公差。
    /// </summary>
    [TestMethod]
    public void Given_HorizontalSeriesAndFormula_When_AutofillRangeRightward_Then_ShiftsColumnsCleanly()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Horiz", ws => ws
                .AddRow(10, 20)
                .AddRow(5, 10))
            .ToBytes();
        byte[] seeded = MorionDocument.OpenWorkbookTemplate(xlsx)
            .SetCellFormula("Horiz", "A3", "=SUM(A1:A2)")
            .ToBytes();

        // Act
        byte[] filled = MorionDocument.OpenWorkbookTemplate(seeded)
            .AutofillRange("Horiz", "A1:B2", "A1:D2")
            .AutofillRange("Horiz", "A3", "A3:D3")
            .ToBytes();

        // Assert
        WorksheetReadData ws = MorionDocument.ReadWorkbook(filled).GetSheet("Horiz");
        Assert.AreEqual(0, OoxmlTestFixtures.ValidateWithOpenXmlSdk(filled, OoxmlDocumentKind.Spreadsheet).Count);
        Assert.AreEqual(30.0, ws.GetCell("C1")!.TryGetDouble(out double c1) ? c1 : -1, 1e-9);
        Assert.AreEqual(40.0, ws.GetCell("D1")!.TryGetDouble(out double d1) ? d1 : -1, 1e-9);
        Assert.AreEqual("SUM(B1:B2)", ws.GetCell("B3")!.Formula);
        Assert.AreEqual("SUM(C1:C2)", ws.GetCell("C3")!.Formula);
        Assert.AreEqual("SUM(D1:D2)", ws.GetCell("D3")!.Formula);
    }

    /// <summary>
    /// 測試設定無效列高或無效欄索引時拋出 ArgumentOutOfRangeException。
    /// </summary>
    [TestMethod]
    public void Given_NonPositiveRowHeight_When_SetRowHeight_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        WorkbookTemplateEditor editor = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook());

        // Act
        Action act = () => editor.SetRowHeight("Sales", 1, 0.0);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>
    /// 測試 CellIsBetween 缺少 Formula2 時 AddConditionalFormatRule 應拋出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_BetweenRuleMissingFormula2_When_AddConditionalFormatRule_Then_ThrowsArgumentException()
    {
        // Arrange
        WorkbookTemplateEditor editor = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook());
        var invalidRule = new SpreadsheetConditionalFormatRule(
            "cf-bad", "B2:B10", SpreadsheetConditionalFormatKind.CellIsBetween, "10", null, "#EBF3FC", "#0F6CBD");

        // Act
        Action act = () => editor.AddConditionalFormatRule("Sales", invalidRule);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>
    /// 測試 AutofillRange 來源與目標範圍未對齊亦不相包覆時應拋出 ArgumentException。
    /// </summary>
    [TestMethod]
    public void Given_MisalignedDisjointRanges_When_AutofillRange_Then_ThrowsArgumentException()
    {
        // Arrange
        WorkbookTemplateEditor editor = MorionDocument.OpenWorkbookTemplate(CreateBaseWorkbook());

        // Act
        Action act = () => editor.AutofillRange("Sales", "A1:B2", "D5:E6");

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    private static byte[] CreateBaseWorkbook() =>
        MorionDocument.CreateWorkbook()
            .AddSheet("Sales", ws => ws
                .AddHeaderRow("Item", "Amount", "Score")
                .AddRow("Alpha", 120, 80)
                .AddRow("Urgent Order", 40, 20))
            .ToBytes();
}
