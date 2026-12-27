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
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class StructuredReadFormulaAndStreamingTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private sealed record OrderRow(string Item, double Amount, decimal Share, DateTime Updated, bool Active);
    private sealed record SummaryRow(string Metric, long Count);

    /// <summary>
    /// 測試 Excel 結構化讀取器可正確解析共用字串、數字、布林、日期、合併儲存格、座標查表與零反射 ReadRows&lt;T&gt; 映射。
    /// </summary>
    [TestMethod]
    public void Given_RichWorkbookWithSharedStringsDatesBoolsMergedAndFormulas_When_ReadingWorkbook_Then_ResolvesTypedValuesAndHeaderRows()
    {
        // Arrange
        DateTime fixedDate = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Unspecified);
        byte[] xlsxBytes = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m
                .Title("Quarterly Orders")
                .Author("Morion QA")
                .CreatedUtc(OoxmlTestFixtures.FixedUtc)
                .ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .AddSheet("Orders", ws => ws
                .AddHeaderRow("Item", "Amount", "Share", "Updated", "Active")
                .AddRow("Core License", 125000.5, 0.625, fixedDate, true)
                .AddRow("Support Plan", 75000.0, 0.375, fixedDate.AddDays(14), false)
                .Cell("A5", c => c.Text("Executive Summary"))
                .MergeCells("A5:E5"))
            .ToBytes();

        // Act
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);
        WorksheetReadData sheet = wb["Orders"];
        IReadOnlyList<OrderRow> orders = wb.ReadRows(
            "Orders",
            row => new OrderRow(
                row["Item"].AsString(),
                row.TryGetDouble("Amount", out double amt) ? amt : 0,
                row.TryGetDecimal("C", out decimal share) ? share : 0m,
                row.TryGetDateTime("Updated", out DateTime dt) ? dt : default,
                row.TryGetBoolean("Active", out bool active) && active),
            hasHeaderRow: true);

        // Assert
        Assert.AreEqual("Quarterly Orders", wb.Metadata.Title);
        Assert.AreEqual("Morion QA", wb.Metadata.Author);
        Assert.AreEqual(1, wb.Sheets.Count);
        Assert.AreEqual(1, sheet.MergedRanges.Count);
        Assert.AreEqual("A5:E5", sheet.MergedRanges[0]);

        SpreadsheetCellData? b2 = sheet.GetCell("B2");
        Assert.IsNotNull(b2);
        Assert.AreSame(b2, sheet.GetCell("$B$2"));
        Assert.AreSame(b2, sheet.GetCell(2, 2));
        Assert.IsTrue(b2.TryGetDouble(out double b2Val));
        Assert.AreEqual(125000.5, b2Val, 1e-6);

        Assert.AreEqual("Core License", sheet.Rows[1][0].AsString());
        Assert.AreEqual("Core License", sheet.Rows[1].GetCell(1).AsString());
        Assert.AreEqual("125000.5", sheet.Rows[1]["B"].AsString());

        Assert.AreEqual(3, orders.Count);
        Assert.AreEqual("Core License", orders[0].Item);
        Assert.AreEqual(125000.5, orders[0].Amount, 1e-6);
        Assert.AreEqual(0.625m, orders[0].Share);
        Assert.AreEqual(fixedDate, orders[0].Updated);
        Assert.IsTrue(orders[0].Active);
        Assert.AreEqual("Support Plan", orders[1].Item);
        Assert.AreEqual(fixedDate.AddDays(14), orders[1].Updated);
        Assert.IsFalse(orders[1].Active);
    }

    /// <summary>
    /// 測試 Excel 1900 閏年修正邊界日期序列（serial 1、59、61）與 inlineStr、str、錯誤碼儲存格解析。
    /// </summary>
    [TestMethod]
    public void Given_Excel1900LeapYearBoundaryDatesAndInlineAndErrorCells_When_ReadingWorkbook_Then_AppliesExact1900AdjustmentAndCellTypes()
    {
        // Arrange
        byte[] xlsxBytes = BuildCustomStylesAndTypesWorkbook();

        // Act
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);
        WorksheetReadData ws = wb.GetSheet("DatesAndTypes");

        // Assert
        SpreadsheetCellData? jan1 = ws.GetCell("A1");
        SpreadsheetCellData? feb28 = ws.GetCell("A2");
        SpreadsheetCellData? mar1 = ws.GetCell("A3");
        SpreadsheetCellData? inlineCell = ws.GetCell("B1");
        SpreadsheetCellData? strCell = ws.GetCell("B2");
        SpreadsheetCellData? errCell = ws.GetCell("B3");

        Assert.IsNotNull(jan1);
        Assert.AreEqual(SpreadsheetReadValueType.Date, jan1.ValueType);
        Assert.IsTrue(jan1.TryGetDateTime(out DateTime d1));
        Assert.AreEqual(new DateTime(1900, 1, 1), d1);

        Assert.IsNotNull(feb28);
        Assert.AreEqual(SpreadsheetReadValueType.Date, feb28.ValueType);
        Assert.IsTrue(feb28.TryGetDateTime(out DateTime d2));
        Assert.AreEqual(new DateTime(1900, 2, 28), d2);

        Assert.IsNotNull(mar1);
        Assert.AreEqual(SpreadsheetReadValueType.Date, mar1.ValueType);
        Assert.IsTrue(mar1.TryGetDateTime(out DateTime d3));
        Assert.AreEqual(new DateTime(1900, 3, 1), d3);

        Assert.IsNotNull(inlineCell);
        Assert.AreEqual(SpreadsheetReadValueType.Text, inlineCell.ValueType);
        Assert.AreEqual("Inline Value", inlineCell.AsString());

        Assert.IsNotNull(strCell);
        Assert.AreEqual(SpreadsheetReadValueType.Text, strCell.ValueType);
        Assert.AreEqual("Formula Cached Text", strCell.AsString());

        Assert.IsNotNull(errCell);
        Assert.AreEqual(SpreadsheetReadValueType.Error, errCell.ValueType);
        Assert.AreEqual("#N/A", errCell.AsString());
    }

    /// <summary>
    /// 測試公式引擎支援四則運算、冪次、負號、括號、字串串接、比較運算子、絕對參照與跨工作表參照（含帶空白名稱）。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithArithmeticConcatComparisonsAndCrossSheetRefs_When_EvaluatingFormulas_Then_ComputesExactResults()
    {
        // Arrange
        byte[] xlsxBytes = MorionDocument.CreateWorkbook()
            .AddSheet("Main", ws => ws
                .Cell("A1", c => c.Number(10))
                .Cell("B2", c => c.Number(4))
                .Cell("C1", c => c.Text("Morion")))
            .AddSheet("Q1 Sales", ws => ws
                .Cell("B2", c => c.Number(100))
                .Cell("B3", c => c.Number(200))
                .Cell("B4", c => c.Number(300))
                .Cell("B5", c => c.Number(400)))
            .AddSheet("Sheet2", ws => ws
                .Cell("A1", c => c.Number(25)))
            .ToBytes();
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);

        // Act
        FormulaValue arith = MorionDocument.EvaluateFormula(wb, "Main", "=(A1 + $B$2) * 2 - 3^2 + -5");
        FormulaValue pct = MorionDocument.EvaluateFormula(wb, "Main", "=A1 * 50%");
        FormulaValue concat = MorionDocument.EvaluateFormula(wb, "Main", "=C1 & \"-\" & $B$2");
        FormulaValue cmpEq = MorionDocument.EvaluateFormula(wb, "Main", "=A1 = 10");
        FormulaValue cmpNe = MorionDocument.EvaluateFormula(wb, "Main", "=A1 <> $B$2");
        FormulaValue cmpLe = MorionDocument.EvaluateFormula(wb, "Main", "=$B$2 <= A1");
        FormulaValue cmpGt = MorionDocument.EvaluateFormula(wb, "Main", "=$B$2 > A1");
        FormulaValue crossSingle = MorionDocument.EvaluateFormula(wb, "Main", "=Sheet2!A1 + A1");
        FormulaValue crossQuoted = MorionDocument.EvaluateFormula(wb, "Main", "=SUM('Q1 Sales'!B2:B5)");

        // Assert
        Assert.AreEqual(14.0, arith.NumberValue, 1e-9);
        Assert.AreEqual(5.0, pct.NumberValue, 1e-9);
        Assert.AreEqual("Morion-4", concat.TextValue);
        Assert.IsTrue(cmpEq.BooleanValue);
        Assert.IsTrue(cmpNe.BooleanValue);
        Assert.IsTrue(cmpLe.BooleanValue);
        Assert.IsFalse(cmpGt.BooleanValue);
        Assert.AreEqual(35.0, crossSingle.NumberValue, 1e-9);
        Assert.AreEqual(1000.0, crossQuoted.NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試公式引擎支援核心聚合與數學函式：SUM、AVERAGE、MIN、MAX、COUNT、COUNTA、ROUND、ROUNDUP、ROUNDDOWN 與 ABS。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithMathAndAggregateFunctions_When_EvaluatingFormulas_Then_ComputesExactResults()
    {
        // Arrange
        byte[] xlsxBytes = MorionDocument.CreateWorkbook()
            .AddSheet("Stats", ws => ws
                .Cell("A1", c => c.Number(10))
                .Cell("A2", c => c.Number(20))
                .Cell("A3", c => c.Number(30))
                .Cell("A4", c => c.Text("Label"))
                .Cell("A5", c => c.Number(40)))
            .ToBytes();
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);

        // Act
        FormulaValue sum = MorionDocument.EvaluateFormula(wb, "Stats", "=SUM(A1:A5)");
        FormulaValue avg = MorionDocument.EvaluateFormula(wb, "Stats", "=AVERAGE(A1:A5)");
        FormulaValue min = MorionDocument.EvaluateFormula(wb, "Stats", "=MIN(A1:A5)");
        FormulaValue max = MorionDocument.EvaluateFormula(wb, "Stats", "=MAX(A1:A5)");
        FormulaValue count = MorionDocument.EvaluateFormula(wb, "Stats", "=COUNT(A1:A6)");
        FormulaValue countA = MorionDocument.EvaluateFormula(wb, "Stats", "=COUNTA(A1:A6)");
        FormulaValue roundPos = MorionDocument.EvaluateFormula(wb, "Stats", "=ROUND(2.345, 2)");
        FormulaValue roundNeg = MorionDocument.EvaluateFormula(wb, "Stats", "=ROUND(1260, -2)");
        FormulaValue roundUp = MorionDocument.EvaluateFormula(wb, "Stats", "=ROUNDUP(3.141, 2)");
        FormulaValue roundDown = MorionDocument.EvaluateFormula(wb, "Stats", "=ROUNDDOWN(0.29, 2)");
        FormulaValue absVal = MorionDocument.EvaluateFormula(wb, "Stats", "=ABS(-42.5)");

        // Assert
        Assert.AreEqual(100.0, sum.NumberValue, 1e-9);
        Assert.AreEqual(25.0, avg.NumberValue, 1e-9);
        Assert.AreEqual(10.0, min.NumberValue, 1e-9);
        Assert.AreEqual(40.0, max.NumberValue, 1e-9);
        Assert.AreEqual(4.0, count.NumberValue, 1e-9);
        Assert.AreEqual(5.0, countA.NumberValue, 1e-9);
        Assert.AreEqual(2.35, roundPos.NumberValue, 1e-9);
        Assert.AreEqual(1300.0, roundNeg.NumberValue, 1e-9);
        Assert.AreEqual(3.15, roundUp.NumberValue, 1e-9);
        Assert.AreEqual(0.29, roundDown.NumberValue, 1e-9);
        Assert.AreEqual(42.5, absVal.NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試公式引擎支援邏輯函式（IF 短路求值、IFERROR、IFS、AND、OR、NOT）與文字函式（LEN、TRIM、UPPER、LOWER、CONCAT、CONCATENATE、LEFT、RIGHT、MID）。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithLogicalAndTextFunctions_When_EvaluatingFormulas_Then_ComputesExactResults()
    {
        // Arrange
        byte[] xlsxBytes = MorionDocument.CreateWorkbook()
            .AddSheet("TextLogic", ws => ws
                .Cell("A1", c => c.Number(0))
                .Cell("A2", c => c.Number(85))
                .Cell("B1", c => c.Text("  Hello   Morion  "))
                .Cell("B2", c => c.Text("Document"))
                .Cell("B3", c => c.Text("Engine")))
            .ToBytes();
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);

        // Act
        FormulaValue ifShortCircuit = MorionDocument.EvaluateFormula(wb, "TextLogic", "=IF(A1=0, 99, 100/A1)");
        FormulaValue ifError = MorionDocument.EvaluateFormula(wb, "TextLogic", "=IFERROR(100/A1, \"Safe\")");
        FormulaValue ifsGrade = MorionDocument.EvaluateFormula(wb, "TextLogic", "=IFS(A2>=90, \"A\", A2>=80, \"B\", TRUE, \"C\")");
        FormulaValue andVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=AND(A2>50, A1=0)");
        FormulaValue orVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=OR(A1>0, A2=85)");
        FormulaValue notVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=NOT(A1>0)");
        FormulaValue trimVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=TRIM(B1)");
        FormulaValue lenVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=LEN(TRIM(B1))");
        FormulaValue upperVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=UPPER(B2)");
        FormulaValue lowerVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=LOWER(B3)");
        FormulaValue concatRange = MorionDocument.EvaluateFormula(wb, "TextLogic", "=CONCAT(B2:B3)");
        FormulaValue concatenate = MorionDocument.EvaluateFormula(wb, "TextLogic", "=CONCATENATE(B2, \" \", B3)");
        FormulaValue leftVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=LEFT(B2, 3)");
        FormulaValue rightVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=RIGHT(B3, 4)");
        FormulaValue midVal = MorionDocument.EvaluateFormula(wb, "TextLogic", "=MID(B2, 4, 4)");

        // Assert
        Assert.AreEqual(99.0, ifShortCircuit.NumberValue, 1e-9);
        Assert.AreEqual("Safe", ifError.TextValue);
        Assert.AreEqual("B", ifsGrade.TextValue);
        Assert.IsTrue(andVal.BooleanValue);
        Assert.IsTrue(orVal.BooleanValue);
        Assert.IsTrue(notVal.BooleanValue);
        Assert.AreEqual("Hello Morion", trimVal.TextValue);
        Assert.AreEqual(12.0, lenVal.NumberValue, 1e-9);
        Assert.AreEqual("DOCUMENT", upperVal.TextValue);
        Assert.AreEqual("engine", lowerVal.TextValue);
        Assert.AreEqual("DocumentEngine", concatRange.TextValue);
        Assert.AreEqual("Document Engine", concatenate.TextValue);
        Assert.AreEqual("Doc", leftVal.TextValue);
        Assert.AreEqual("gine", rightVal.TextValue);
        Assert.AreEqual("umen", midVal.TextValue);
    }

    /// <summary>
    /// 測試公式引擎支援查表與條件聚合函式：VLOOKUP、INDEX、MATCH、XLOOKUP、SUMIF 與 COUNTIF。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithLookupAndConditionalFunctions_When_EvaluatingFormulas_Then_ComputesExactResults()
    {
        // Arrange
        byte[] xlsxBytes = MorionDocument.CreateWorkbook()
            .AddSheet("Lookup", ws => ws
                .AddHeaderRow("SKU", "Category", "Price", "TierThreshold")
                .AddRow("SKU-100", "Pro GPU", 1200, 0)
                .AddRow("SKU-200", "Pro CPU", 800, 500)
                .AddRow("SKU-300", "Basic RAM", 200, 1000)
                .AddRow("SKU-200", "Pro CPU v2", 950, 2000))
            .ToBytes();
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);

        // Act
        FormulaValue vlookupExact = MorionDocument.EvaluateFormula(wb, "Lookup", "=VLOOKUP(\"SKU-300\", A2:C5, 3, FALSE)");
        FormulaValue vlookupApprox = MorionDocument.EvaluateFormula(wb, "Lookup", "=VLOOKUP(750, D2:D5, 1, TRUE)");
        FormulaValue matchExact = MorionDocument.EvaluateFormula(wb, "Lookup", "=MATCH(\"SKU-300\", A2:A5, 0)");
        FormulaValue indexMatch = MorionDocument.EvaluateFormula(wb, "Lookup", "=INDEX(B2:C5, MATCH(\"SKU-300\", A2:A5, 0), 1)");
        FormulaValue xlookupExact = MorionDocument.EvaluateFormula(wb, "Lookup", "=XLOOKUP(\"SKU-100\", A2:A5, C2:C5, -1)");
        FormulaValue xlookupReverse = MorionDocument.EvaluateFormula(wb, "Lookup", "=XLOOKUP(\"SKU-200\", A2:A5, B2:B5, \"None\", 0, -1)");
        FormulaValue xlookupFallback = MorionDocument.EvaluateFormula(wb, "Lookup", "=XLOOKUP(\"SKU-999\", A2:A5, B2:B5, \"Missing\")");
        FormulaValue xlookupWildcard = MorionDocument.EvaluateFormula(wb, "Lookup", "=XLOOKUP(\"Basic*\", B2:B5, C2:C5, 0, 2)");
        FormulaValue sumIfNumeric = MorionDocument.EvaluateFormula(wb, "Lookup", "=SUMIF(C2:C5, \">=800\")");
        FormulaValue sumIfWildcard = MorionDocument.EvaluateFormula(wb, "Lookup", "=SUMIF(B2:B5, \"Pro*\", C2:C5)");
        FormulaValue countIf = MorionDocument.EvaluateFormula(wb, "Lookup", "=COUNTIF(C2:C5, \">500\")");

        // Assert
        Assert.AreEqual(200.0, vlookupExact.NumberValue, 1e-9);
        Assert.AreEqual(500.0, vlookupApprox.NumberValue, 1e-9);
        Assert.AreEqual(3.0, matchExact.NumberValue, 1e-9);
        Assert.AreEqual("Basic RAM", indexMatch.TextValue);
        Assert.AreEqual(1200.0, xlookupExact.NumberValue, 1e-9);
        Assert.AreEqual("Pro CPU v2", xlookupReverse.TextValue);
        Assert.AreEqual("Missing", xlookupFallback.TextValue);
        Assert.AreEqual(200.0, xlookupWildcard.NumberValue, 1e-9);
        Assert.AreEqual(2950.0, sumIfNumeric.NumberValue, 1e-9);
        Assert.AreEqual(2950.0, sumIfWildcard.NumberValue, 1e-9);
        Assert.AreEqual(3.0, countIf.NumberValue, 1e-9);
    }

    /// <summary>
    /// 測試公式引擎對除以零與直接/間接循環參照應回傳安全錯誤碼且不發生堆疊溢位。
    /// </summary>
    [TestMethod]
    public void Given_FormulasWithDivisionByZeroAndCircularReferences_When_EvaluatingFormulas_Then_ReturnsSafeErrorCodes()
    {
        // Arrange
        byte[] xlsxBytes = MorionDocument.CreateWorkbook()
            .AddSheet("Cycles", ws => ws
                .Cell("A1", c => c.Formula("=A1 + 1"))
                .Cell("B1", c => c.Formula("=C1 + 5"))
                .Cell("C1", c => c.Formula("=B1 * 2"))
                .Cell("D1", c => c.Formula("=10 / 0")))
            .ToBytes();
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);

        // Act
        FormulaValue selfCycle = MorionDocument.EvaluateFormula(wb, "Cycles", "=A1");
        FormulaValue mutualCycle = MorionDocument.EvaluateFormula(wb, "Cycles", "=B1");
        FormulaValue divZero = MorionDocument.EvaluateFormula(wb, "Cycles", "=D1");
        FormulaValue guarded = MorionDocument.EvaluateFormula(wb, "Cycles", "=IFERROR(B1, \"CycleGuarded\")");

        // Assert
        Assert.AreEqual(FormulaValueKind.Error, selfCycle.Kind);
        Assert.AreEqual(FormulaValue.CircularRefError, selfCycle.ErrorCode);
        Assert.AreEqual(FormulaValueKind.Error, mutualCycle.Kind);
        Assert.AreEqual(FormulaValue.CircularRefError, mutualCycle.ErrorCode);
        Assert.AreEqual(FormulaValueKind.Error, divZero.Kind);
        Assert.AreEqual(FormulaValue.DivZeroError, divZero.ErrorCode);
        Assert.AreEqual("CycleGuarded", guarded.TextValue);
    }

    /// <summary>
    /// 測試 EvaluateWorkbookFormulas 應將數值、字串、布林與錯誤公式計算結果回寫至 XML 快取標籤 &lt;v&gt;，並通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_WorkbookWithUncachedFormulas_When_CallingEvaluateWorkbookFormulas_Then_PersistsCachedValuesAndPassesOpenXmlSdk()
    {
        // Arrange
        byte[] sourceBytes = MorionDocument.CreateWorkbook()
            .AddSheet("Inputs", ws => ws
                .AddHeaderRow("Item", "Price", "Qty")
                .AddRow("Node", 150.5, 4)
                .AddRow("Switch", 80.0, 5))
            .AddSheet("Calc", ws => ws
                .Cell("A1", c => c.Formula("=Inputs!B2 * Inputs!C2 + Inputs!B3 * Inputs!C3").Bold().NumberFormat("#,##0.00"))
                .Cell("A2", c => c.Formula("=UPPER(Inputs!A2) & \":OK\""))
                .Cell("A3", c => c.Formula("=A1 > 1000"))
                .Cell("A4", c => c.Formula("=1 / 0")))
            .ToBytes();

        // Act
        byte[] evaluatedBytes = MorionDocument.EvaluateWorkbookFormulas(sourceBytes);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(evaluatedBytes, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData readBack = MorionDocument.ReadWorkbook(evaluatedBytes);
        WorksheetReadData calc = readBack["Calc"];

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(calc.GetCell("A1")!.TryGetDouble(out double total));
        Assert.AreEqual(1002.0, total, 1e-6);
        Assert.AreEqual("Inputs!B2 * Inputs!C2 + Inputs!B3 * Inputs!C3", calc.GetCell("A1")!.Formula);
        Assert.IsNotNull(calc.GetCell("A1")!.StyleIndex);

        Assert.AreEqual(SpreadsheetReadValueType.Text, calc.GetCell("A2")!.ValueType);
        Assert.AreEqual("NODE:OK", calc.GetCell("A2")!.AsString());

        Assert.AreEqual(SpreadsheetReadValueType.Boolean, calc.GetCell("A3")!.ValueType);
        Assert.IsTrue(calc.GetCell("A3")!.TryGetBoolean(out bool overThousand));
        Assert.IsTrue(overThousand);

        Assert.AreEqual(SpreadsheetReadValueType.Error, calc.GetCell("A4")!.ValueType);
        Assert.AreEqual("#DIV/0!", calc.GetCell("A4")!.AsString());
    }

    /// <summary>
    /// 測試低記憶體串流寫入器與串流讀取器往返處理 50,000 列多工作表資料，應完整保留筆數、型別與標頭欄位索引。
    /// </summary>
    [TestMethod]
    public void Given_StreamingWorkbookWith50000RowsAndMultipleSheets_When_RoundTrippingWithStreamingReader_Then_PreservesAllRowsAndTypes()
    {
        // Arrange
        const int targetRows = 50_000;
        DateTime baseDate = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        byte[] xlsxBytes;

        using (var ms = new MemoryStream())
        {
            using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook(ms, leaveOpen: true, new StreamingWorkbookOptions
            {
                Title = "50K Telemetry Export",
                Author = "Morion Streaming Engine",
                EntryTimestampUtc = OoxmlTestFixtures.FixedUtc
            }))
            {
                writer.BeginSheet("LargeData", "Id", "Code", "Amount", "Active", "RecordDate");
                for (int i = 1; i <= targetRows; i++)
                {
                    if (i == 1)
                    {
                        writer.WriteRow(i, $"REC-{i:D5}", 12.5, true, baseDate);
                    }
                    else
                    {
                        writer.WriteTypedRow(
                            i,
                            $"REC-{i:D5}",
                            i * 1.25,
                            (i & 1) == 0,
                            baseDate.AddDays(i % 365));
                    }
                }

                writer.BeginSheet("Summary", "Metric", "Count");
                writer.WriteRow("TotalRows", targetRows);
                writer.WriteRow("Sheets", 2);
                writer.Finish();
            }

            xlsxBytes = ms.ToArray();
        }

        // Act
        int count = 0;
        long firstId = 0, midId = 0, lastId = 0;
        string firstCode = string.Empty, midCode = string.Empty, lastCode = string.Empty;
        double midAmount = 0, lastAmount = 0;
        bool firstActive = false, lastActive = false;
        DateTime firstDate = default, lastDate = default;
        IReadOnlyList<string> headers;
        List<SummaryRow> summaryRows;

        using (StreamingWorkbookReader reader = MorionDocument.OpenStreamingWorkbookReader(xlsxBytes))
        {
            headers = reader.ReadHeaders("LargeData");
            foreach (SpreadsheetRowData row in reader.StreamReadRows("LargeData", hasHeaderRow: true))
            {
                count++;
                if (count == 1)
                {
                    row.TryGetInt64("Id", out firstId);
                    firstCode = row.GetString("Code");
                    row.TryGetBoolean("Active", out firstActive);
                    row.TryGetDateTime("RecordDate", out firstDate);
                }
                else if (count == 25_000)
                {
                    row.TryGetInt64("Id", out midId);
                    midCode = row.GetString("Code");
                    row.TryGetDouble("Amount", out midAmount);
                }
                else if (count == targetRows)
                {
                    row.TryGetInt64("Id", out lastId);
                    lastCode = row.GetString("Code");
                    row.TryGetDouble("Amount", out lastAmount);
                    row.TryGetBoolean("Active", out lastActive);
                    row.TryGetDateTime("RecordDate", out lastDate);
                }
            }

            summaryRows = reader.StreamReadRows(
                "Summary",
                r => new SummaryRow(r["Metric"].AsString(), r.TryGetInt64("Count", out long c) ? c : 0),
                hasHeaderRow: true).ToList();
        }

        // Assert
        Assert.AreEqual(5, headers.Count);
        Assert.AreEqual("RecordDate", headers[4]);
        Assert.AreEqual(targetRows, count);

        Assert.AreEqual(1L, firstId);
        Assert.AreEqual("REC-00001", firstCode);
        Assert.IsTrue(firstActive);
        Assert.AreEqual(baseDate, firstDate);

        Assert.AreEqual(25_000L, midId);
        Assert.AreEqual("REC-25000", midCode);
        Assert.AreEqual(25_000 * 1.25, midAmount, 1e-6);

        Assert.AreEqual(50_000L, lastId);
        Assert.AreEqual("REC-50000", lastCode);
        Assert.AreEqual(50_000 * 1.25, lastAmount, 1e-6);
        Assert.IsTrue(lastActive);
        Assert.AreEqual(baseDate.AddDays(50_000 % 365), lastDate);

        Assert.AreEqual(2, summaryRows.Count);
        Assert.AreEqual("TotalRows", summaryRows[0].Metric);
        Assert.AreEqual(targetRows, summaryRows[0].Count);
    }

    /// <summary>
    /// 測試串流寫入器產出之工作簿應通過 MorionDocument.Validate 與 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_StreamingWorkbook_When_ValidatingWithMorionAndOpenXmlSdk_Then_ReturnsZeroErrors()
    {
        // Arrange
        using var ms = new MemoryStream();
        using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook(ms, leaveOpen: true, new StreamingWorkbookOptions
        {
            Title = "Validated Streaming Sheet",
            Author = "Morion QA",
            EntryTimestampUtc = OoxmlTestFixtures.FixedUtc
        }))
        {
            writer.BeginSheet("Invoices", "ID", "Note", "Total", "Paid", "IssuedOn", "Formula")
                  .WriteRow(1, "  Trimmed?  ", 199.95m, true, new DateTime(2026, 6, 1), StreamingCellValue.FromFormula("=C2*2"))
                  .WriteRow(2, null, 450.25, false, new DateOnly(2026, 6, 15))
                  .BeginSheet("Notes")
                  .WriteRow("Plain row without headers")
                  .Finish();
        }
        byte[] bytes = ms.ToArray();

        // Act
        using var validateStream = new MemoryStream(bytes, writable: false);
        OoxmlValidationReport morionReport = MorionDocument.Validate(validateStream, OoxmlDocumentKind.Spreadsheet);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.IsTrue(morionReport.IsValid, string.Join("; ", morionReport.Issues));
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試 Word 結構化讀取器可完整解析標題階層、對齊、Run 樣式與超連結、合併表格（gridSpan/vMerge）、書籤、批註與頁首頁尾。
    /// </summary>
    [TestMethod]
    public void Given_RichWordDocumentWithHeadingsRunsTablesBookmarksCommentsAndHeadersFooters_When_ReadingWordDocument_Then_PopulatesCompleteDom()
    {
        // Arrange
        byte[] docxBytes = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Architecture Spec").Author("Morion Architect").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("Confidential Header")
            .WithFooter("Footer Notice", TextAlignment.Right)
            .AddHeading("1. System Overview", 1, "sec_overview")
            .AddHeading("1.1 Core Modules", 2)
            .AddParagraph(p => p
                .Align(TextAlignment.Center)
                .AddRun("BoldAccent ", r => r.Bold().Italic().Underline().Color("#0F6CBD").FontSize(13.5))
                .AddHyperlink("Portal", "https://example.com/portal")
                .AddText(" ")
                .AddInternalLink("Jump", "sec_overview")
                .AddText(" ")
                .AddComment("annotated", "Looks solid.", "Alice Lin", dateUtc: OoxmlTestFixtures.FixedUtc))
            .AddTable(t => t
                .AddHeaderRow("Group", "Metric", "Value")
                .AddRow(r => r
                    .AddCell("Core", c => c.RowSpan(2))
                    .AddCell("Combined", c => c.ColSpan(2)))
                .AddRow(r => r
                    .AddCell("Latency")
                    .AddCell("12ms")))
            .ToBytes();

        // Act
        WordReadDocument doc = MorionDocument.ReadWordDocument(docxBytes);

        // Assert
        Assert.AreEqual("Architecture Spec", doc.Metadata.Title);
        Assert.AreEqual("Morion Architect", doc.Metadata.Author);

        Assert.AreEqual(3, doc.Paragraphs.Count);
        Assert.AreEqual(1, doc.Paragraphs[0].HeadingLevel);
        Assert.AreEqual("Heading1", doc.Paragraphs[0].StyleId);
        Assert.AreEqual("1. System Overview", doc.Paragraphs[0].Text);
        Assert.AreEqual(2, doc.Paragraphs[1].HeadingLevel);

        WordReadParagraph styledPara = doc.Paragraphs[2];
        Assert.AreEqual(TextAlignment.Center, styledPara.Alignment);
        WordReadRun firstRun = styledPara.Runs[0];
        Assert.AreEqual("BoldAccent ", firstRun.Text);
        Assert.IsTrue(firstRun.Bold);
        Assert.IsTrue(firstRun.Italic);
        Assert.IsTrue(firstRun.Underline);
        Assert.AreEqual("0F6CBD", firstRun.ColorHex);
        Assert.AreEqual(13.5, firstRun.FontSizePt);

        WordReadRun? extLink = styledPara.Runs.FirstOrDefault(r => r.Text == "Portal");
        Assert.IsNotNull(extLink);
        Assert.AreEqual("https://example.com/portal", extLink.HyperlinkUri);

        WordReadRun? intLink = styledPara.Runs.FirstOrDefault(r => r.Text == "Jump");
        Assert.IsNotNull(intLink);
        Assert.AreEqual("#sec_overview", intLink.HyperlinkUri);

        Assert.AreEqual(1, doc.Tables.Count);
        WordReadTable table = doc.Tables[0];
        Assert.AreEqual(3, table.Rows.Count);
        Assert.IsTrue(table.Rows[0].IsHeader);
        Assert.AreEqual(WordVerticalMergeKind.Restart, table.Rows[1].Cells[0].VerticalMerge);
        Assert.AreEqual(2, table.Rows[1].Cells[1].GridSpan);
        Assert.AreEqual("Combined", table.Rows[1].Cells[1].Text);
        Assert.AreEqual(WordVerticalMergeKind.Continue, table.Rows[2].Cells[0].VerticalMerge);
        Assert.AreEqual("Latency", table.Rows[2].Cells[1].Text);

        Assert.AreEqual(1, doc.Bookmarks.Count);
        Assert.AreEqual("sec_overview", doc.Bookmarks[0].Name);

        Assert.AreEqual(1, doc.Comments.Count);
        Assert.AreEqual("Alice Lin", doc.Comments[0].Author);
        Assert.AreEqual(OoxmlTestFixtures.FixedUtc, doc.Comments[0].Date);
        Assert.AreEqual("Looks solid.", doc.Comments[0].Text);

        Assert.AreEqual(1, doc.Headers.Count);
        Assert.AreEqual(WordHeaderFooterKind.Default, doc.Headers[0].Kind);
        StringAssert.Contains(doc.Headers[0].Text, "Confidential Header", StringComparison.Ordinal);

        Assert.AreEqual(1, doc.Footers.Count);
        Assert.AreEqual(WordHeaderFooterKind.Default, doc.Footers[0].Kind);
        StringAssert.Contains(doc.Footers[0].Text, "Footer Notice", StringComparison.Ordinal);
    }

    /// <summary>
    /// 測試 Word 結構化讀取器可解析追蹤修訂（w:ins 新增與 w:del 刪除，含作者與時間）以及經由 document.xml.rels 對應的多種頁首頁尾。
    /// </summary>
    [TestMethod]
    public void Given_WordDocumentWithTrackedChangesAndMultipleHeadersFooters_When_ReadingWordDocument_Then_ExtractsInsertionsDeletionsAndResolvedHeaderFooters()
    {
        // Arrange
        byte[] docxBytes = BuildWordWithTrackedChangesAndFirstPageHeader();
        using var stream = new MemoryStream(docxBytes, writable: false);

        // Act
        WordReadDocument doc = MorionDocument.ReadWordDocument(stream);

        // Assert
        Assert.AreEqual(1, doc.Paragraphs.Count);
        Assert.AreEqual("Policy revised clause.", doc.Paragraphs[0].Text);

        Assert.AreEqual(2, doc.TrackedChanges.Count);
        Assert.AreEqual(WordTrackedChangeKind.Deletion, doc.TrackedChanges[0].Kind);
        Assert.AreEqual("Bob Chen", doc.TrackedChanges[0].Author);
        Assert.AreEqual(new DateTime(2026, 5, 20, 9, 30, 0, DateTimeKind.Utc), doc.TrackedChanges[0].Date);
        Assert.AreEqual("legacy ", doc.TrackedChanges[0].Text);

        Assert.AreEqual(WordTrackedChangeKind.Insertion, doc.TrackedChanges[1].Kind);
        Assert.AreEqual("Alice Lin", doc.TrackedChanges[1].Author);
        Assert.AreEqual(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc), doc.TrackedChanges[1].Date);
        Assert.AreEqual("revised ", doc.TrackedChanges[1].Text);

        Assert.AreEqual(2, doc.Headers.Count);
        Assert.IsTrue(doc.Headers.Any(h => h.Kind == WordHeaderFooterKind.First && h.Text == "Cover Page Header"));
        Assert.IsTrue(doc.Headers.Any(h => h.Kind == WordHeaderFooterKind.Default && h.Text == "Running Body Header"));
        Assert.AreEqual(1, doc.Footers.Count);
        Assert.AreEqual("Running Body Footer", doc.Footers[0].Text);
    }

    private static byte[] BuildCustomStylesAndTypesWorkbook()
    {
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("DatesAndTypes", ws => ws.Cell("A1", c => c.Number(1)))
            .ToBytes();

        using var inMs = new MemoryStream(baseXlsx, writable: false);
        using var inZip = new ZipArchive(inMs, ZipArchiveMode.Read);
        using var outMs = new MemoryStream();
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry src in inZip.Entries)
            {
                ZipArchiveEntry dst = outZip.CreateEntry(src.FullName, CompressionLevel.Optimal);
                dst.LastWriteTime = src.LastWriteTime;

                if (string.Equals(src.FullName, "xl/styles.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument stylesDoc;
                    using (Stream s = src.Open()) stylesDoc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                    XElement cellXfs = stylesDoc.Root!.Element(S + "cellXfs")!;
                    cellXfs.Add(new XElement(S + "xf",
                        new XAttribute("numFmtId", "14"),
                        new XAttribute("fontId", "0"),
                        new XAttribute("fillId", "0"),
                        new XAttribute("borderId", "0"),
                        new XAttribute("xfId", "0"),
                        new XAttribute("applyNumberFormat", "1")));
                    cellXfs.SetAttributeValue("count", cellXfs.Elements(S + "xf").Count().ToString(CultureInfo.InvariantCulture));
                    WriteXDoc(dst, stylesDoc);
                }
                else if (string.Equals(src.FullName, "xl/worksheets/sheet1.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument wsDoc;
                    using (Stream s = src.Open()) wsDoc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                    XElement sheetData = wsDoc.Root!.Element(S + "sheetData")!;
                    sheetData.RemoveAll();
                    sheetData.Add(
                        new XElement(S + "row", new XAttribute("r", "1"),
                            new XElement(S + "c", new XAttribute("r", "A1"), new XAttribute("s", "1"), new XElement(S + "v", "1")),
                            new XElement(S + "c", new XAttribute("r", "B1"), new XAttribute("t", "inlineStr"),
                                new XElement(S + "is", new XElement(S + "t", "Inline Value")))),
                        new XElement(S + "row", new XAttribute("r", "2"),
                            new XElement(S + "c", new XAttribute("r", "A2"), new XAttribute("s", "1"), new XElement(S + "v", "59")),
                            new XElement(S + "c", new XAttribute("r", "B2"), new XAttribute("t", "str"),
                                new XElement(S + "f", "\"Formula Cached Text\""),
                                new XElement(S + "v", "Formula Cached Text"))),
                        new XElement(S + "row", new XAttribute("r", "3"),
                            new XElement(S + "c", new XAttribute("r", "A3"), new XAttribute("s", "1"), new XElement(S + "v", "61")),
                            new XElement(S + "c", new XAttribute("r", "B3"), new XAttribute("t", "e"), new XElement(S + "v", "#N/A"))));
                    WriteXDoc(dst, wsDoc);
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

    private static byte[] BuildWordWithTrackedChangesAndFirstPageHeader()
    {
        byte[] baseDocx = MorionDocument.CreateWord()
            .WithHeader("Running Body Header")
            .WithFooter("Running Body Footer")
            .AddParagraph("placeholder")
            .ToBytes();

        using var inMs = new MemoryStream(baseDocx, writable: false);
        using var inZip = new ZipArchive(inMs, ZipArchiveMode.Read);
        using var outMs = new MemoryStream();
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry src in inZip.Entries)
            {
                ZipArchiveEntry dst = outZip.CreateEntry(src.FullName, CompressionLevel.Optimal);
                dst.LastWriteTime = src.LastWriteTime;

                if (string.Equals(src.FullName, "word/document.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument doc;
                    using (Stream s = src.Open()) doc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                    XElement body = doc.Root!.Element(W + "body")!;
                    XElement p = body.Element(W + "p")!;
                    p.RemoveNodes();
                    p.Add(
                        new XElement(W + "r", new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), "Policy ")),
                        new XElement(W + "del",
                            new XAttribute(W + "id", "1"),
                            new XAttribute(W + "author", "Bob Chen"),
                            new XAttribute(W + "date", "2026-05-20T09:30:00Z"),
                            new XElement(W + "r", new XElement(W + "delText", new XAttribute(XNamespace.Xml + "space", "preserve"), "legacy "))),
                        new XElement(W + "ins",
                            new XAttribute(W + "id", "2"),
                            new XAttribute(W + "author", "Alice Lin"),
                            new XAttribute(W + "date", "2026-06-01T12:00:00Z"),
                            new XElement(W + "r", new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), "revised "))),
                        new XElement(W + "r", new XElement(W + "t", "clause.")));

                    XElement sectPr = body.Element(W + "sectPr")!;
                    sectPr.AddFirst(new XElement(W + "headerReference",
                        new XAttribute(W + "type", "first"),
                        new XAttribute(R + "id", "rIdFirstHdr")));
                    WriteXDoc(dst, doc);
                }
                else if (string.Equals(src.FullName, "word/_rels/document.xml.rels", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument relsDoc;
                    using (Stream s = src.Open()) relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                    relsDoc.Root!.Add(new XElement(RelNs + "Relationship",
                        new XAttribute("Id", "rIdFirstHdr"),
                        new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/header"),
                        new XAttribute("Target", "header2.xml")));
                    WriteXDoc(dst, relsDoc);
                }
                else if (string.Equals(src.FullName, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument ctDoc;
                    using (Stream s = src.Open()) ctDoc = OoxmlXmlSecurity.LoadSecureXDocument(s);
                    ctDoc.Root!.Add(new XElement(CtNs + "Override",
                        new XAttribute("PartName", "/word/header2.xml"),
                        new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml")));
                    WriteXDoc(dst, ctDoc);
                }
                else
                {
                    using Stream s = src.Open();
                    using Stream d = dst.Open();
                    s.CopyTo(d);
                }
            }

            ZipArchiveEntry hdr2 = outZip.CreateEntry("word/header2.xml", CompressionLevel.Optimal);
            hdr2.LastWriteTime = new DateTimeOffset(OoxmlTestFixtures.FixedUtc);
            var hdrDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W + "hdr",
                    new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "Cover Page Header")))));
            WriteXDoc(hdr2, hdrDoc);
        }

        return outMs.ToArray();
    }

    private static void WriteXDoc(ZipArchiveEntry entry, XDocument doc)
    {
        using Stream s = entry.Open();
        using var w = XmlWriter.Create(s, new XmlWriterSettings
        {
            Encoding = Utf8NoBom,
            Indent = false,
            OmitXmlDeclaration = false,
            CloseOutput = false
        });
        doc.Save(w);
    }
}
