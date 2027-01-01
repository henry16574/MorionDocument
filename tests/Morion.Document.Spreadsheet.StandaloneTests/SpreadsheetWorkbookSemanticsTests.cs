using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Spreadsheet.StandaloneTests;

/// <summary>
/// 驗證 Cycle 1 深度稽核所發現之 Spreadsheet 引擎、525 公式函式、串流寫入、合併、範本編輯與匯出缺陷修復。
/// </summary>
[TestClass]
public sealed class SpreadsheetWorkbookSemanticsTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// 驗證 UTF-8 緩衝寫入器處理超過 8 KiB 之長 CJK 字串與長中繼資料時不會拋出 ArgumentException（C1）。
    /// </summary>
    [TestMethod]
    public void Given_LongCjkCellTextAndLongMetadata_When_BuildingWorkbook_Then_WritesAndReadsBackWithoutBufferOverflow()
    {
        // Arrange
        string longCjk = new('中', 3000);
        string longDesc = new('A', 1200);
        WorkbookBuilder wb = MorionSpreadsheet.Create()
            .WithMetadata(m => m.Description(longDesc))
            .AddSheet("LongText", ws => ws.Cell("A1", c => c.Text(longCjk)));

        // Act
        byte[] xlsx = wb.ToBytes();
        WorkbookReadData read = WorkbookReader.Read(xlsx);

        // Assert
        Assert.AreEqual(longCjk, read.GetSheet("LongText").GetCell("A1")!.RawValue);
        Assert.AreEqual(longDesc, read.Metadata.Description);
    }

    /// <summary>
    /// 驗證公式引擎在最大列號 1,048,576 跨相鄰工作表求值時不發生位元碰撞（C2）。
    /// </summary>
    [TestMethod]
    public void Given_FormulasAtMaxRow1048576AcrossAdjacentSheets_When_Evaluated_Then_DoesNotCollideInCache()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("Sheet1", [new InMemorySpreadsheetCell(1_048_576, 1, SpreadsheetReadValueType.Empty, null, Formula: "=100")]),
            new InMemoryWorksheet("Sheet2", [new InMemorySpreadsheetCell(1_048_576, 1, SpreadsheetReadValueType.Empty, null, Formula: "=200")])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(100.0, results[("Sheet1", 1_048_576, 1)].NumberValue, 1e-9);
        Assert.AreEqual(200.0, results[("Sheet2", 1_048_576, 1)].NumberValue, 1e-9);
    }

    /// <summary>
    /// 驗證 LET 與 LAMBDA 區域變數範疇嚴格隔離，不外洩至其他儲存格或動態呼叫端（C3）。
    /// </summary>
    [TestMethod]
    public void Given_LetScopeReferencingAnotherCellAndDynamicLambda_When_Evaluated_Then_IsolatesLexicalScope()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("S1",
            [
                new InMemorySpreadsheetCell(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "=LET(x, 999, B1)"),
                new InMemorySpreadsheetCell(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=x + 1"),
                new InMemorySpreadsheetCell(2, 1, SpreadsheetReadValueType.Empty, null, Formula: "=LET(f, LAMBDA(x, x + y), LET(y, 100, f(5)))")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(FormulaValue.NameError, results[("S1", 1, 2)].ErrorCode);
        Assert.AreEqual(FormulaValue.NameError, results[("S1", 2, 1)].ErrorCode);
    }

    /// <summary>
    /// 驗證極深陣列一元負號與二元加法鏈在解析與求值時安全受限，不觸發不可捕獲之 StackOverflowException（C4）。
    /// </summary>
    [TestMethod]
    public void Given_DeeplyNestedUnaryArrayAndBinaryChain_When_Evaluated_Then_TerminatesSafelyWithoutStackOverflow()
    {
        // Arrange
        string deepUnaryArray = "={" + new string('-', 5000) + "1}";
        string deepSumChain = "=" + string.Join("+", Enumerable.Repeat("1", 5000));

        // Act
        FormulaValue r1 = EvalSingle(deepUnaryArray);
        FormulaValue r2 = EvalSingle(deepSumChain);

        // Assert
        Assert.IsTrue(r1.IsError || r1.Kind == FormulaValueKind.Number);
        Assert.IsTrue(r2.IsError || Math.Abs(r2.NumberValue - 5000.0) < 1e-6);
    }

    /// <summary>
    /// 驗證含 MAP+LAMBDA 與 LET 同名工作表參照之公式寫出正確的 _xlfn. 與 _xlpm. 相容前綴（C5）。
    /// </summary>
    [TestMethod]
    public void Given_MapLambdaAndLetWithMatchingSheetName_When_BuildingWorkbook_Then_EmitsValidXmlCompatibilityPrefixes()
    {
        // Arrange
        byte[] xlsx = MorionSpreadsheet.Create()
            .AddSheet("Data", ws =>
            {
                ws.Cell("A1", c => c.Number(5));
                ws.Cell("B1", c => c.Formula("=MAP(A1:A1, LAMBDA(x, x*2))"));
                ws.Cell("B2", c => c.Formula("=LET(Data, 10, Data!A1 + Data)"));
            })
            .ToBytes();

        // Act
        XDocument wsXml = ReadZipXmlEntry(xlsx, "xl/worksheets/sheet1.xml");
        List<string> formulas = wsXml.Descendants(S + "f").Select(f => f.Value).ToList();

        // Assert
        StringAssert.Contains(formulas[0], "_xlfn.MAP(");
        StringAssert.Contains(formulas[0], "_xlfn.LAMBDA(_xlpm.x,");
        StringAssert.Contains(formulas[1], "Data!A1");
        Assert.IsFalse(formulas[1].Contains("_xlpm.Data!A1", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 LINEST、MINVERSE 與 MDETERM 在一般年份與寬動態範圍對角矩陣下數值穩定且精確（C6）。
    /// </summary>
    [TestMethod]
    public void Given_CalendarYearsLinestAndWideScaleDiagonalMatrices_When_Evaluated_Then_ComputesAccurateResults()
    {
        // Arrange
        const string linestFormula = "=INDEX(LINEST({10;20;30;40}, {2020;2021;2022;2023}), 1, 1)";
        const string mdetermFormula = "=MDETERM({10000000000,0;0,0.00001})";
        const string minverseFormula = "=INDEX(MINVERSE({1000000000,0;0,0.00001}), 2, 2)";

        // Act
        FormulaValue linestSlope = EvalSingle(linestFormula);
        FormulaValue mdeterm = EvalSingle(mdetermFormula);
        FormulaValue minverse = EvalSingle(minverseFormula);

        // Assert
        Assert.AreEqual(10.0, linestSlope.NumberValue, 1e-6);
        Assert.AreEqual(100000.0, mdeterm.NumberValue, 1e-3);
        Assert.AreEqual(100000.0, minverse.NumberValue, 1e-3);
    }

    /// <summary>
    /// 驗證 PIVOTBY 空資料、債券溢位序號、文字函數 int 溢位、TAKE int.MinValue 與極限日期 TEXT 皆安全回傳而不拋出未處理例外（C7）。
    /// </summary>
    [TestMethod]
    public void Given_CrashTriggeringFormulaInputs_When_Evaluated_Then_ReturnsValidValuesOrExcelErrorsWithoutThrowing()
    {
        // Arrange
        const string pivotFormula = "=PIVOTBY({\"R\"},{\"C\"},{\"V\"},SUM,3,0,,0)";
        const string coupFormula = "=COUPNUM(100, 3000000, 2)";
        const string leftFormula = "=LEFT(\"hello\", 2147483648)";
        const string takeFormula = "=TAKE({1;2;3}, -2147483648)";
        const string textMaxFormula = "=TEXT(2958465.999999, \"mmmmm\")";

        // Act
        FormulaValue pivot = EvalSingle(pivotFormula);
        FormulaValue coup = EvalSingle(coupFormula);
        FormulaValue left = EvalSingle(leftFormula);
        FormulaValue take = EvalSingle(takeFormula);
        FormulaValue textMax = EvalSingle(textMaxFormula);

        // Assert
        Assert.IsTrue(pivot.IsError || pivot.Kind == FormulaValueKind.Array);
        Assert.AreEqual(FormulaValue.NumError, coup.ErrorCode);
        Assert.AreEqual("hello", left.TextValue);
        Assert.IsFalse(take.IsError);
        Assert.IsNotNull(textMax);
    }

    /// <summary>
    /// 驗證 WorkbookMerger 合併兩個含傳統註解與 VeryHidden 工作表之活頁簿時，不覆寫基底 VML 且保留隱藏狀態（C8）。
    /// </summary>
    [TestMethod]
    public void Given_TwoWorkbooksWithCommentsAndVeryHiddenSheet_When_Merged_Then_PreservesBothVmlAndVisibility()
    {
        // Arrange
        byte[] wb1 = MorionSpreadsheet.Create()
            .AddSheet("Base", ws =>
            {
                ws.Cell("A1", c => c.Text("B1"));
                ws.AddComment("A1", "BaseNote", "Author1");
            })
            .ToBytes();
        byte[] wb2 = MorionSpreadsheet.Create()
            .AddSheet("Secret", ws =>
            {
                ws.Visibility(WorksheetVisibility.VeryHidden);
                ws.Cell("A1", c => c.Text("S1"));
                ws.AddComment("A1", "SecNote", "Author2");
            })
            .ToBytes();

        // Act
        byte[] merged = MorionSpreadsheet.Merge([wb1, wb2]);
        WorkbookReadData read = WorkbookReader.Read(merged);
        int vmlCount = CountZipEntriesWithExtension(merged, ".vml");

        // Assert
        Assert.AreEqual(2, vmlCount);
        Assert.AreEqual(WorksheetVisibility.VeryHidden, read.GetSheet("Secret").Visibility);
        Assert.IsTrue(read.GetSheet("Base").Comments.Any(c => c.Text.Contains("BaseNote", StringComparison.Ordinal)));
        Assert.IsTrue(read.GetSheet("Secret").Comments.Any(c => c.Text.Contains("SecNote", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 驗證 1904 日期系統活頁簿之建置期公式快取正確套用 1904 紀元，且超界 1904 序號回傳錯誤而非崩潰（H1、H2）。
    /// </summary>
    [TestMethod]
    public void Given_Date1904WorkbookWithFormulaAndOverMaxSerial_When_BuiltAndEvaluated_Then_Uses1904EpochAndGuardsOverflow()
    {
        // Arrange
        byte[] xlsx = MorionSpreadsheet.Create()
            .UseDate1904(true)
            .AddSheet("D1904", ws =>
            {
                ws.Cell("A1", c => c.Date(new DateTime(2026, 6, 15)));
                ws.Cell("B1", c => c.Formula("=YEAR(A1)"));
                ws.Cell("B2", c => c.Formula("=YEAR(2958000)"));
            })
            .ToBytes();

        // Act
        WorkbookReadData read = WorkbookReader.Read(xlsx);
        WorksheetReadData ws = read.GetSheet("D1904");
        bool hasYear = ws.GetCell("B1")!.TryGetDouble(out double yr);
        SpreadsheetCellData overCell = ws.GetCell("B2")!;

        // Assert
        Assert.IsTrue(hasYear);
        Assert.AreEqual(2026.0, yr, 1e-6);
        Assert.AreEqual(SpreadsheetReadValueType.Error, overCell.ValueType);
    }

    /// <summary>
    /// 驗證未分隔之標準日期格式碼（如 yyyyMMdd）於寫入 styles.xml 時不會被誤加引號（H3）。
    /// </summary>
    [TestMethod]
    public void Given_UnseparatedDateFormatCodeYyyyMmDd_When_BuildingWorkbook_Then_EmitsUnquotedFormatCode()
    {
        // Arrange
        byte[] xlsx = MorionSpreadsheet.Create()
            .AddSheet("Fmt", ws => ws.Cell("A1", c => c.Date(new DateTime(2026, 5, 1)).NumberFormat("yyyyMMdd")))
            .ToBytes();

        // Act
        XDocument stylesXml = ReadZipXmlEntry(xlsx, "xl/styles.xml");
        List<string> codes = stylesXml.Descendants(S + "numFmt")
            .Select(e => (string?)e.Attribute("formatCode") ?? string.Empty)
            .ToList();

        // Assert
        Assert.IsTrue(codes.Any(c => string.Equals(c, "yyyyMMdd", StringComparison.Ordinal)));
    }

    /// <summary>
    /// 驗證條件準則不將 "Nan"/"Infinity" 誤判為數值，且支援布林不等式與錯誤準則（H4）。
    /// </summary>
    [TestMethod]
    public void Given_NanTextAndBooleanInequalityCriteria_When_EvaluatingCountIf_Then_MatchesExcelSemantics()
    {
        // Arrange
        const string f1 = "=COUNTIF({\"Nan\"}, \"Nan\")";
        const string f2 = "=COUNT(\"Nan\", \"Infinity\")";
        const string f3 = "=COUNTIF({TRUE, FALSE}, \">FALSE\")";

        // Act
        FormulaValue countNan = EvalSingle(f1);
        FormulaValue countFn = EvalSingle(f2);
        FormulaValue countBoolGt = EvalSingle(f3);

        // Assert
        Assert.AreEqual(1.0, countNan.NumberValue, 1e-9);
        Assert.AreEqual(0.0, countFn.NumberValue, 1e-9);
        Assert.AreEqual(1.0, countBoolGt.NumberValue, 1e-9);
    }

    /// <summary>
    /// 驗證全欄/全列交集 A:A 5:5 與指向尚未溢出動態陣列之全欄 SUM(B:B) 正確求值（H5）。
    /// </summary>
    [TestMethod]
    public void Given_FullColumnIntersectionAndUpstreamSpill_When_Evaluated_Then_ComputesAccurateResults()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("S1",
            [
                new InMemorySpreadsheetCell(1, 1, SpreadsheetReadValueType.Empty, null, Formula: "=SUM(B:B)"),
                new InMemorySpreadsheetCell(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=SEQUENCE(10)"),
                new InMemorySpreadsheetCell(2, 1, SpreadsheetReadValueType.Empty, null, Formula: "=ROW(A:A 5:5)")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> results =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(55.0, results[("S1", 1, 1)].NumberValue, 1e-9);
        Assert.AreEqual(5.0, results[("S1", 2, 1)].NumberValue, 1e-9);
    }

    /// <summary>
    /// 驗證 TEXTBEFORE 負索引多字元分隔符、FIXED 超界小數位與 REDUCE 省略初值（以首元素為種子）之公式行為（H13、H14）。
    /// </summary>
    [TestMethod]
    public void Given_TextBeforeNegativeIndexFixedOverflowAndReduceOmittedInit_When_Evaluated_Then_MatchesExcel()
    {
        // Arrange
        const string tbFormula = "=TEXTBEFORE(\"hello world\", \"world\", -1)";
        const string fixedFormula = "=FIXED(123.45, 400)";
        const string reduceFormula = "=REDUCE(, {2, 4, 6}, LAMBDA(a, b, a * b))";

        // Act
        FormulaValue tb = EvalSingle(tbFormula);
        FormulaValue fixedOver = EvalSingle(fixedFormula);
        FormulaValue reduce = EvalSingle(reduceFormula);

        // Assert
        Assert.AreEqual("hello ", tb.TextValue);
        Assert.AreEqual(FormulaValue.ValueError, fixedOver.ErrorCode);
        Assert.AreEqual(48.0, reduce.NumberValue, 1e-9);
    }

    /// <summary>
    /// 驗證 WEEKNUM(0)、ISOWEEKNUM(1)、FACT 溢位、GAMMA.DIST 大參數、BESSELJ、COTH 與 F.DIST 極限值修正（H16–H21）。
    /// </summary>
    [TestMethod]
    public void Given_DateCombinatoricsSpecialMathAndDistEdgeCases_When_Evaluated_Then_MatchesExpectedValues()
    {
        // Arrange
        const string week0F = "=WEEKNUM(0, 1)";
        const string iso1F = "=ISOWEEKNUM(1)";
        const string factOverF = "=FACT(2147483648)";
        const string gammaBigF = "=GAMMA.DIST(1000000, 1000000, 1, TRUE)";
        const string besselF = "=BESSELJ(501, 500)";
        const string cothF = "=COTH(710)";
        const string fdistF = "=F.DIST(1E308, 2, 10, TRUE)";

        // Act
        FormulaValue week0 = EvalSingle(week0F);
        FormulaValue iso1 = EvalSingle(iso1F);
        FormulaValue factOver = EvalSingle(factOverF);
        FormulaValue gammaBig = EvalSingle(gammaBigF);
        FormulaValue bessel = EvalSingle(besselF);
        FormulaValue coth = EvalSingle(cothF);
        FormulaValue fdist = EvalSingle(fdistF);

        // Assert
        Assert.AreEqual(0.0, week0.NumberValue, 1e-9);
        Assert.AreEqual(52.0, iso1.NumberValue, 1e-9);
        Assert.AreEqual(FormulaValue.NumError, factOver.ErrorCode);
        Assert.AreEqual(0.5, gammaBig.NumberValue, 0.01);
        Assert.IsTrue(Math.Abs(bessel.NumberValue) <= 1.0);
        Assert.AreEqual(1.0, coth.NumberValue, 1e-9);
        Assert.AreEqual(1.0, fdist.NumberValue, 1e-9);
    }

    /// <summary>
    /// 驗證 XMATCH 二分搜尋含尾端空白儲存格、ROUND 極端小數位、TEXT 經過時間與 Am/Pm 及 INDIRECT 拒絕函式執行（H22、M1、M8、M9）。
    /// </summary>
    [TestMethod]
    public void Given_XMatchTrailingBlanksRoundExtremeTextElapsedAndIndirectFunc_When_Evaluated_Then_MatchesExcel()
    {
        // Arrange
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("S1",
            [
                new InMemorySpreadsheetCell(1, 1, SpreadsheetReadValueType.Number, "10", NumericValue: 10),
                new InMemorySpreadsheetCell(2, 1, SpreadsheetReadValueType.Number, "20", NumericValue: 20),
                new InMemorySpreadsheetCell(3, 1, SpreadsheetReadValueType.Number, "30", NumericValue: 30),
                new InMemorySpreadsheetCell(4, 1, SpreadsheetReadValueType.Number, "40", NumericValue: 40),
                new InMemorySpreadsheetCell(5, 1, SpreadsheetReadValueType.Number, "50", NumericValue: 50),
                new InMemorySpreadsheetCell(1, 2, SpreadsheetReadValueType.Empty, null, Formula: "=XMATCH(30, A1:A20, 0, 2)"),
                new InMemorySpreadsheetCell(2, 2, SpreadsheetReadValueType.Empty, null, Formula: "=ROUND(1.23, 310)"),
                new InMemorySpreadsheetCell(3, 2, SpreadsheetReadValueType.Empty, null, Formula: "=TEXT(3599.6/86400, \"[h]:mm:ss\")"),
                new InMemorySpreadsheetCell(4, 2, SpreadsheetReadValueType.Empty, null, Formula: "=TEXT(0.5, \"h:mm Am/Pm\")"),
                new InMemorySpreadsheetCell(5, 2, SpreadsheetReadValueType.Empty, null, Formula: "=TEXT(1500000, \"0.0,\")"),
                new InMemorySpreadsheetCell(6, 2, SpreadsheetReadValueType.Empty, null, Formula: "=INDIRECT(\"OFFSET(A1,1,0)\")")
            ])
        ];

        // Act
        IReadOnlyDictionary<(string SheetName, int Row1Based, int Column1Based), FormulaValue> r =
            SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets);

        // Assert
        Assert.AreEqual(3.0, r[("S1", 1, 2)].NumberValue, 1e-9);
        Assert.AreEqual(1.23, r[("S1", 2, 2)].NumberValue, 1e-9);
        Assert.AreEqual("1:00:00", r[("S1", 3, 2)].TextValue);
        Assert.AreEqual("12:00 PM", r[("S1", 4, 2)].TextValue);
        Assert.AreEqual("1500.0", r[("S1", 5, 2)].TextValue);
        Assert.AreEqual(FormulaValue.RefError, r[("S1", 6, 2)].ErrorCode);
    }

    /// <summary>
    /// 驗證 1904 活頁簿中先呼叫 cell.Date 再覆寫 cell.Number 時不會殘留舊的 RawDateValue（M3）。
    /// </summary>
    [TestMethod]
    public void Given_Date1904CellOverwrittenWithNumber_When_BuiltAndRead_Then_WritesNumberNotStaleDate()
    {
        // Arrange
        byte[] xlsx = MorionSpreadsheet.Create()
            .UseDate1904(true)
            .AddSheet("S1", ws =>
            {
                ws.Cell("A1", c => c.Date(new DateTime(2025, 1, 1)));
                ws.Cell("A1", c => c.Number(42.5));
            })
            .ToBytes();

        // Act
        WorkbookReadData read = WorkbookReader.Read(xlsx);
        bool hasNum = read.GetSheet("S1").GetCell("A1")!.TryGetDouble(out double val);

        // Assert
        Assert.IsTrue(hasNum);
        Assert.AreEqual(42.5, val, 1e-6);
    }

    private static FormulaValue EvalSingle(string formula)
    {
        IReadOnlyList<InMemoryWorksheet> sheets =
        [
            new InMemoryWorksheet("S1", [new InMemorySpreadsheetCell(1, 1, SpreadsheetReadValueType.Empty, null, Formula: formula)])
        ];
        return SpreadsheetFormulaEvaluator.EvaluateAllFormulas(sheets)[("S1", 1, 1)];
    }

    private static XDocument ReadZipXmlEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = archive.Entries.First(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        using Stream s = entry.Open();
        return XDocument.Load(s);
    }

    private static int CountZipEntriesWithExtension(byte[] zipBytes, string ext)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        return archive.Entries.Count(e => e.FullName.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }
}
