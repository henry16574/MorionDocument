using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document 1.5.0</c> 企業級 A1 Notation 引擎、R1C1 互轉、範圍幾何運算、
/// 公式相對參照平移以及 Excel 範圍讀寫／欄列增刪／樣式套用與 OpenXmlValidator 零錯誤合規性。
/// </summary>
[TestClass]
public sealed class A1NotationAndRangeTests
{
    private static readonly string TempDir = Path.Combine(Path.GetTempPath(), "MorionDocumentA1NotationTests");

    private static readonly byte[] Minimal1X1Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2Z0AAAAASUVORK5CYII=");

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

    /// <summary>測試欄位名稱與 1-based 欄位索引於 Excel 最大邊界 (<c>A..XFD</c> / <c>1..16384</c>) 雙向轉換與越界拒斥。</summary>
    [TestMethod]
    [DataRow(1, "A")]
    [DataRow(26, "Z")]
    [DataRow(27, "AA")]
    [DataRow(702, "ZZ")]
    [DataRow(703, "AAA")]
    [DataRow(16384, "XFD")]
    public void Given_ColumnIndex_When_ConvertingToAndFromColumnName_Then_RoundTripsAcrossBounds(int index, string expectedName)
    {
        // Arrange
        bool invalidLow = A1Notation.TryColumnIndexToName(0, out _);
        bool invalidHigh = A1Notation.TryColumnIndexToName(16385, out _);
        bool invalidColName = A1Notation.TryColumnNameToIndex("XFE", out _);

        // Act
        string name = A1Notation.ColumnIndexToName(index);
        int parsed = A1Notation.ColumnNameToIndex(name);

        // Assert
        Assert.IsFalse(invalidLow);
        Assert.IsFalse(invalidHigh);
        Assert.IsFalse(invalidColName);
        Assert.AreEqual(expectedName, name);
        Assert.AreEqual(index, parsed);
    }

    /// <summary>測試 <see cref="A1CellAddress"/> 解析相對、混合與絕對鎖定座標，以及 <c>R1C1</c> 雙向轉換。</summary>
    [TestMethod]
    public void Given_A1CellAddress_When_ConvertingAbsoluteAndR1C1_Then_RoundTripsDeterministically()
    {
        // Arrange
        var anchor = A1CellAddress.Parse("C4");
        var mixed = A1CellAddress.Parse("$E7");

        // Act
        string r1c1Mixed = mixed.ToR1C1(anchor);
        A1CellAddress parsedBack = A1CellAddress.FromR1C1(r1c1Mixed, anchor);
        A1CellAddress absTarget = A1CellAddress.Parse("$B$3");
        string absR1c1 = absTarget.ToR1C1(anchor);
        A1CellAddress absBack = A1CellAddress.FromR1C1(absR1c1, anchor);

        // Assert
        Assert.AreEqual("R[3]C5", r1c1Mixed);
        Assert.AreEqual(mixed, parsedBack);
        Assert.AreEqual("R3C2", absR1c1);
        Assert.AreEqual(absTarget, absBack);
    }

    /// <summary>測試 <see cref="A1Range"/> 解析矩形、反序正規化、引用工作表名稱、3D 跨表、整欄與整列格式，以及多範圍聯集。</summary>
    [TestMethod]
    public void Given_ComplexA1RangeExpressions_When_ParsingAndMeasuring_Then_NormalizesAndPreservesMetadata()
    {
        // Arrange
        A1Range reversed = A1Range.Parse("D10:B3");
        // Act
        A1Range quotedSheet = A1Range.Parse("'Q1 ''Ops'' Sales'!$B$2:$E$6");
        A1Range threeDim = A1Range.Parse("Sheet1:Sheet3!A1:C5");
        A1Range fullCol = A1Range.Parse("Sheet1!$B:D");
        A1Range fullRow = A1Range.Parse("2:5");
        A1MultiRange multi = A1MultiRange.Parse("A1:B5, 'Q1 Sales'!D1:E5");

        // Assert
        Assert.AreEqual("B3:D10", reversed.ToA1String());
        Assert.AreEqual("Q1 'Ops' Sales", quotedSheet.SheetName);
        Assert.AreEqual(5, quotedSheet.RowCount);
        Assert.AreEqual(4, quotedSheet.ColumnCount);
        Assert.AreEqual("'Q1 ''Ops'' Sales'!$B$2:$E$6", quotedSheet.ToA1String());
        Assert.IsTrue(threeDim.Is3D);
        Assert.AreEqual("Sheet1", threeDim.SheetName);
        Assert.AreEqual("Sheet3", threeDim.EndSheetName);
        Assert.AreEqual(A1RangeKind.FullColumn, fullCol.Kind);
        Assert.AreEqual(A1RangeKind.FullRow, fullRow.Kind);
        Assert.AreEqual(2, multi.Ranges.Count);
        Assert.AreEqual("A1:B5 D1:E5", multi.ToSqrefString());
    }

    /// <summary>測試 <see cref="A1Range"/> 幾何交集、擴張、位移、縮放、邊界裁剪與儲存格列舉。</summary>
    [TestMethod]
    public void Given_TwoOverlappingA1Ranges_When_ApplyingAlgebra_Then_ComputesExactGeometry()
    {
        // Arrange
        A1Range a = A1Range.Parse("B2:E6");
        A1Range b = A1Range.Parse("D4:G8");

        // Act
        bool hasIntersect = a.TryIntersect(b, out A1Range intersection);
        A1Range expanded = a.ExpandToInclude(b);
        A1Range shifted = intersection.Offset(1, -1);
        A1Range resized = shifted.Resize(2, 3);
        A1CellAddress[] enumerated = intersection.EnumerateCells().ToArray();

        // Assert
        Assert.IsTrue(hasIntersect);
        Assert.AreEqual("D4:E6", intersection.ToA1String());
        Assert.AreEqual("B2:G8", expanded.ToA1String());
        Assert.AreEqual("C5:D7", shifted.ToA1String());
        Assert.AreEqual("C5:E6", resized.ToA1String());
        Assert.AreEqual(6, enumerated.Length);
        Assert.AreEqual("D4", enumerated[0].ToA1String());
        Assert.AreEqual("E6", enumerated[^1].ToA1String());
    }

    /// <summary>測試 <see cref="A1FormulaReferenceRewriter"/> 在複製平移與插入／刪除行列時精準重寫公式並跳過文字與科學記號常數。</summary>
    [TestMethod]
    public void Given_ExcelFormula_When_ShiftingRowsColumnsAndTranslating_Then_PreservesLiteralsAndProducesExactReferences()
    {
        // Arrange
        string formula = """=SUM(B2:$D$5)+AVERAGE('Q1 Sales'!C3:C8)+1E2+IF(A1>0,"SUM(B2)","OK")""";

        // Act
        string translated = A1FormulaReferenceRewriter.TranslateFormula("=B2+$C$3+1E2", rowDelta: 2, colDelta: 1);
        string afterRowInsert = A1FormulaReferenceRewriter.ShiftOnRowInsert(formula, insertAtRow1Based: 3, count: 2, targetSheetName: "Main", formulaSheetName: "Main");
        string afterRowDelete = A1FormulaReferenceRewriter.ShiftOnRowDelete("=SUM(B2:B6)+C4", deleteAtRow1Based: 4, count: 1);
        string afterColDelete = A1FormulaReferenceRewriter.ShiftOnColumnDelete("=B2+SUM(C2:E2)", deleteAtCol1Based: 2, count: 1);

        // Assert
        Assert.AreEqual("=C4+$C$3+1E2", translated);
        StringAssert.Contains(afterRowInsert, "B2:$D$7");
        StringAssert.Contains(afterRowInsert, "'Q1 Sales'!C3:C8");
        StringAssert.Contains(afterRowInsert, "+1E2+");
        StringAssert.Contains(afterRowInsert, "\"SUM(B2)\"");
        Assert.AreEqual("=SUM(B2:B5)+#REF!", afterRowDelete);
        Assert.AreEqual("=#REF!+SUM(B2:D2)", afterColDelete);
    }

    /// <summary>測試 <see cref="WorksheetBuilder"/> 與 <see cref="MorionDocument.ReadWorkbookRange(byte[], string, string?)"/> 的高階 A1 範圍寫入、插圖與讀取，並驗證 OpenXmlValidator 零錯誤。</summary>
    [TestMethod]
    public async Task Given_WorkbookBuiltWithA1RangeApis_When_ReadingRangeSyncAndAsync_Then_ReturnsExactGridAndPassesOpenXmlValidator()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sales", ws => ws
                .SetRange("A1:C3", new object?[][]
                {
                    new object?[] { "Item", "Qty", "Price" },
                    new object?[] { "Pen", 4, 12.5 },
                    new object?[] { "Total", "=SUM(B2:B2)", "=B2*C2" }
                })
                .MergeCells(A1Range.Parse("A5:C5"))
                .AutoFilter(A1Range.Parse("A1:C3"))
                .AddImage(Minimal1X1Png, "E2", 16, 16))
            .ToBytes();
        byte[] evaluated = MorionDocument.EvaluateWorkbookFormulas(xlsx);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(evaluated, OoxmlDocumentKind.Spreadsheet);

        // Act
        SpreadsheetRangeReadData slice = MorionDocument.ReadWorkbookRange(evaluated, "Sales!B2:C3");
        SpreadsheetRangeReadData asyncSlice = await MorionDocument.ReadWorkbookRangeAsync(evaluated, "'Sales'!A:B");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(2, slice.RowCount);
        Assert.AreEqual(2, slice.ColumnCount);
        Assert.AreEqual("4", slice.GetCell(0, 0).AsString());
        Assert.AreEqual("50", slice.GetCellByA1("C3")!.AsString());
        Assert.AreEqual(3, asyncSlice.RowCount);
        Assert.AreEqual("Pen", asyncSlice.GetCell(1, 0).AsString());
    }

    /// <summary>測試 <see cref="WorkbookTemplateEditor"/> 之工作表 A1 範圍讀寫、插入／刪除行列公式平移、設定欄寬與範圍樣式並通過 OpenXmlValidator。</summary>
    [TestMethod]
    public void Given_ExistingWorkbook_When_ApplyingTemplateEditorA1Operations_Then_PreservesSchemaAndShiftsFormulas()
    {
        // Arrange
        byte[] seed = MorionDocument.CreateWorkbook()
            .AddSheet("Budget", ws => ws
                .SetRange("A1:C4", new object?[][]
                {
                    new object?[] { "Item", "Q1", "Q2" },
                    new object?[] { "Cloud", 100, 120 },
                    new object?[] { "Backup", 80, 90 },
                    new object?[] { "Total", "=SUM(B2:B3)", "=SUM(C2:C3)" }
                }))
            .ToBytes();
        string outputPath = Path.Combine(TempDir, "edited_a1.xlsx");

        // Act
        WorkbookTemplateEditor editor = MorionDocument.OpenWorkbookTemplate(seed);
        editor.InsertRow("Budget", row1Based: 3, count: 1)
            .SetRangeValues("Budget!A3:C3", new object?[][] { new object?[] { "Storage", 50, 80 } })
            .InsertColumn("Budget", columnLetter: "B", count: 1)
            .SetCellValue("Budget!B1", "Code")
            .SetCellValue("Budget!B2", "C-01")
            .SetCellValue("Budget!B3", "S-02")
            .SetCellValue("Budget!B4", "B-03")
            .StyleRange("Budget", "A1:D1", new SpreadsheetRangeStyleOptions
            {
                Bold = true,
                FillHex = "#0F6CBD",
                FontColorHex = "#FFFFFF",
                BorderStyle = SpreadsheetBorderStyle.Thin
            })
            .SetColumnWidth("Budget", "A:D", 18.0)
            .SetAutoFilter("Budget", "A1:D5")
            .MergeCells("Budget", "A7:D7")
            .SetCellValue("Budget!A7", "Approved")
            .ClearRange("Budget", "B3:B3");
        byte[] edited = MorionDocument.EvaluateWorkbookFormulas(editor.ToBytes());
        File.WriteAllBytes(outputPath, edited);

        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(edited);
        SpreadsheetCellData? q1Total = wb.GetSheet("Budget").GetCell("C5");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(q1Total);
        Assert.AreEqual("SUM(C2:C4)", q1Total.Formula);
        Assert.AreEqual("230", q1Total.AsString());
        Assert.AreEqual(string.Empty, wb.GetSheet("Budget").GetCell("B3")?.AsString() ?? string.Empty);
    }

    /// <summary>測試當公式參照不需變動時，<see cref="A1FormulaReferenceRewriter"/> 於暖機後應直接回傳原字串參考且維持 0 bytes 託管堆積配置。</summary>
    [TestMethod]
    public void Given_UnchangedFormula_When_RenamingSheetAndShiftingRow_Then_ReturnsOriginalReferenceWithZeroAllocation()
    {
        // Arrange
        string formula = """=SUM(B2:$D$5)+AVERAGE('Q1 Sales'!C3:C8)+1E2+IF(A1>0,"SUM(B2)","OK")""";
        _ = A1FormulaReferenceRewriter.RenameSheet(formula, "Archive", "Archive2026");
        _ = A1FormulaReferenceRewriter.ShiftOnRowInsert(formula, insertAtRow1Based: 50, count: 2, targetSheetName: "Main", formulaSheetName: "Main");
        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        string afterRename = A1FormulaReferenceRewriter.RenameSheet(formula, "Archive", "Archive2026");
        string afterShift = A1FormulaReferenceRewriter.ShiftOnRowInsert(formula, insertAtRow1Based: 50, count: 2, targetSheetName: "Main", formulaSheetName: "Main");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.AreSame(formula, afterRename);
        Assert.AreSame(formula, afterShift);
        Assert.AreEqual(0L, allocated, "未變動公式掃描於暖機後不得產生任何託管堆積配置（閉包或 StringBuilder）。");
    }
}
