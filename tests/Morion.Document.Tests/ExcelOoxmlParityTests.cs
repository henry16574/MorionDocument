using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;

namespace Morion.Document.Tests;

[TestClass]
public sealed class ExcelOoxmlParityTests
{
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Xdr = "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace Xda = "http://schemas.microsoft.com/office/spreadsheetml/2017/dynamicarray";
    private static readonly XNamespace X14 = "http://schemas.microsoft.com/office/spreadsheetml/2009/9/main";
    private static readonly byte[] FixedSalt16 =
        [0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF, 0x01];
    private static readonly string[] SlaveRefs = ["C2", "C3"];
    private static readonly int[] ExpectedRowBreaks = [10];
    private static readonly int[] ExpectedColBreaks = [2];
    private static readonly string[] ExpectedRegions = ["East", "West"];
    private static readonly double[] StreamColWidths = [18.5, 14.0, 20.0];

    #region P0 File Integrity & Formula Compatibility

    /// <summary>測試當活頁簿含既有 calcChain.xml 時，經由 WorkbookTemplateEditor 修改公式後應完整移除 calcChain 部件、關聯與內容型別覆寫並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_WorkbookWithCalcChain_When_EditedViaWorkbookTemplateEditor_Then_RemovesCalcChainPartRelAndOverride()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sheet1", ws => ws.Cell("A1", c => c.Integer(10)).Cell("A2", c => c.Formula("A1*2"))).ToBytes();
        byte[] withCalcChain = InjectCalcChain(baseXlsx);

        // Act
        byte[] edited = MorionDocument.EditWorkbook(withCalcChain).SetCellFormula("Sheet1", "A2", "=A1*3").ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsFalse(HasZipEntry(edited, "xl/calcChain.xml"));
        Assert.IsFalse(ReadZipEntryText(edited, "xl/_rels/workbook.xml.rels").Contains("calcChain", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(ReadZipEntryText(edited, "[Content_Types].xml").Contains("calcChain", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>測試當活頁簿含既有 calcChain.xml 時，執行 EvaluateWorkbookFormulas 應一併清除 calcChain 部件、關聯與內容型別覆寫並通過驗證。</summary>
    [TestMethod]
    public void Given_WorkbookWithCalcChain_When_EvaluateWorkbookFormulasRuns_Then_RemovesCalcChainPartRelAndOverride()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sheet1", ws => ws.Cell("A1", c => c.Integer(25)).Cell("B1", c => c.Formula("A1+5"))).ToBytes();
        byte[] withCalcChain = InjectCalcChain(baseXlsx);

        // Act
        byte[] evaluated = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(withCalcChain);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(evaluated, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsFalse(HasZipEntry(evaluated, "xl/calcChain.xml"));
        Assert.IsFalse(ReadZipEntryText(evaluated, "xl/_rels/workbook.xml.rels").Contains("calcChain", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(ReadZipEntryText(evaluated, "[Content_Types].xml").Contains("calcChain", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>測試 Excel 365 現代函數與 LET/LAMBDA 區域參數前綴改寫，應正確補上 _xlfn.、_xlfn._xlws. 與 _xlpm.，且不得改動字串常值或重複加前綴。</summary>
    [TestMethod]
    public void Given_Excel365FormulasWithStringsAndLetLambda_When_AddXmlCompatibilityPrefixes_Then_RewritesOnlyUnprefixedCallsAndParams()
    {
        // Arrange
        const string formula = "LET(x,SORT(FILTER(A1:A5,A1:A5>0)),XLOOKUP(\"FILTER(1,2)\",A1:A5,B1:B5,_xlfn.TEXTJOIN(\",\",TRUE,x)))";

        // Act
        string rewritten = MorionDocument.AddExcelFormulaCompatibilityPrefixes(formula);

        // Assert
        StringAssert.Contains(rewritten, "_xlfn.LET(_xlpm.x,_xlfn._xlws.SORT(_xlfn._xlws.FILTER(");
        StringAssert.Contains(rewritten, "_xlfn.XLOOKUP(\"FILTER(1,2)\"");
        StringAssert.Contains(rewritten, "_xlfn.TEXTJOIN(\",\",TRUE,_xlpm.x)");
        Assert.IsFalse(rewritten.Contains("_xlfn._xlfn.", StringComparison.Ordinal));
    }

    /// <summary>測試傳統公式不含現代函數時，AddXmlCompatibilityPrefixes 於暖機後執行應嚴格為零配置且回傳原字串參考。</summary>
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

    /// <summary>測試於 WorkbookBuilder 撰寫動態陣列公式時，應輸出 xl/metadata.xml、xda:dynamicArrayProperties、儲存格 cm=\"1\" 與 _xlfn. 前綴並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_DynamicArrayFormulasOnWorkbookBuilder_When_Built_Then_EmitsMetadataPartCmAttributeAndXlfnPrefixes()
    {
        // Arrange
        WorkbookBuilder wb = MorionDocument.CreateWorkbook().AddSheet("Data", ws => ws
            .Cell("A1", c => c.Integer(30)).Cell("A2", c => c.Integer(10)).Cell("A3", c => c.Integer(20))
            .Cell("B1", c => c.Formula("=SORT(FILTER(A1:A3,A1:A3>10))").DynamicArray())
            .Cell("C1", c => c.Formula("=XLOOKUP(20,A1:A3,A1:A3)")));

        // Act
        byte[] bytes = wb.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);
        XDocument metaDoc = ReadZipEntryXml(bytes, "xl/metadata.xml");
        XDocument wsDoc = ReadZipEntryXml(bytes, "xl/worksheets/sheet1.xml");
        XElement b1Cell = wsDoc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "B1");
        XElement c1Cell = wsDoc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "C1");

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("1", (string?)b1Cell.Attribute("cm"));
        StringAssert.Contains(b1Cell.Element(S + "f")!.Value, "_xlfn._xlws.SORT(_xlfn._xlws.FILTER(");
        StringAssert.Contains(c1Cell.Element(S + "f")!.Value, "_xlfn.XLOOKUP(");
        Assert.IsNotNull(metaDoc.Descendants(Xda + "dynamicArrayProperties").FirstOrDefault());
        StringAssert.Contains(ReadZipEntryText(bytes, "xl/_rels/workbook.xml.rels"), "metadata.xml");
        StringAssert.Contains(ReadZipEntryText(bytes, "[Content_Types].xml"), "sheetMetadata+xml");
    }

    /// <summary>測試 1x1 CSE 陣列公式經 EvaluateWorkbookFormulas 重算後，應保留 t=\"array\" 與 ref 屬性並更新快取結果。</summary>
    [TestMethod]
    public void Given_SingleCellCseArrayFormula_When_EvaluateWorkbookFormulasRuns_Then_PreservesArrayTypeAndRef()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("Sheet1", ws => ws
            .Cell("A1", c => c.Integer(2)).Cell("B1", c => c.Integer(3))
            .Cell("A2", c => c.Integer(4)).Cell("B2", c => c.Integer(5))
            .Cell("C1", c => c.Formula("SUM(A1:A2*B1:B2)"))).ToBytes();
        byte[] withCse = MutateZipXml(baseXlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XElement f = doc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "C1").Element(S + "f")!;
            f.SetAttributeValue("t", "array");
            f.SetAttributeValue("ref", "C1");
        });

        // Act
        byte[] evaluated = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(withCse);
        XDocument wsDoc = ReadZipEntryXml(evaluated, "xl/worksheets/sheet1.xml");
        XElement c1 = wsDoc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "C1");
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(evaluated, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("array", (string?)c1.Element(S + "f")?.Attribute("t"));
        Assert.AreEqual("C1", (string?)c1.Element(S + "f")?.Attribute("ref"));
        Assert.AreEqual("26", c1.Element(S + "v")?.Value);
    }

    /// <summary>測試外部活頁簿參照與回傳 #CONNECT! 之公式若已含既有快取值，EvaluateWorkbookFormulas 應保留原本快取值不覆寫。</summary>
    [TestMethod]
    public void Given_ExternalWorkbookRefAndConnectFormulaWithCache_When_EvaluateWorkbookFormulasRuns_Then_PreservesCachedValues()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sheet1", ws => ws.Cell("A1", c => c.Formula("1+1")).Cell("A2", c => c.Formula("1+1"))).ToBytes();
        byte[] withExternalAndConnect = MutateZipXml(baseXlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XElement a1 = doc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "A1");
            a1.Element(S + "f")!.Value = "'[ExternalBook.xlsx]Sheet1'!A1";
            a1.Element(S + "v")!.Value = "42";
            XElement a2 = doc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "A2");
            a2.SetAttributeValue("t", "str");
            a2.Element(S + "f")!.Value = "_xlfn.IMAGE(\"https://contoso.example/logo.png\")";
            a2.Element(S + "v")!.Value = "CachedLogo";
        });

        // Act
        byte[] evaluated = SpreadsheetFormulaEvaluator.EvaluateWorkbookFormulas(withExternalAndConnect);
        WorkbookReadData read = MorionDocument.ReadWorkbook(evaluated);

        // Assert
        Assert.AreEqual("42", read["Sheet1"].GetCell("A1")?.RawValue);
        Assert.AreEqual("CachedLogo", read["Sheet1"].GetCell("A2")?.RawValue);
    }

    /// <summary>測試 WorkbookTemplateEditor 設定 RecalculateFormulasOnSave 為 false 時，儲存後應保留公式原本快取值而不重算覆寫。</summary>
    [TestMethod]
    public void Given_WorkbookWithCachedFormula_When_SavedWithRecalculateFormulasOnSaveFalse_Then_PreservesOriginalCachedValue()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sheet1", ws => ws.Cell("A1", c => c.Integer(5)).Cell("B1", c => c.Formula("A1*2"))).ToBytes();
        byte[] withCustomCache = MutateZipXml(baseXlsx, "xl/worksheets/sheet1.xml", doc =>
            doc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "B1").Element(S + "v")!.Value = "999");

        // Act
        byte[] saved = MorionDocument.EditWorkbook(withCustomCache)
            .SetRecalculateFormulasOnSave(false).SetCellValue("Sheet1", "A1", 50).ToBytes();
        WorkbookReadData read = MorionDocument.ReadWorkbook(saved);

        // Assert
        Assert.AreEqual("999", read["Sheet1"].GetCell("B1")?.RawValue);
    }

    #endregion

    #region P0 WorkbookTemplateEditor Non-Destructive Edits & Coordinate Shifting

    /// <summary>測試 StyleRange 僅套用粗體變更時應合併保留既有數值格式、填滿、框線與對齊，並對重複樣式去重且通過驗證。</summary>
    [TestMethod]
    public void Given_StyledCellsWithNumFmtFillBorderAlign_When_StyleRangeAppliesBoldDelta_Then_MergesWithoutWipingAndDeduplicates()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("Sales", ws => ws
            .Cell("A1", c => c.Number(1234.5).NumberFormat("#,##0.00").Fill("FFF4CE").Border(SpreadsheetBorderStyle.Thin, "242424").Align(TextAlignment.Right))
            .Cell("A2", c => c.Number(6789.1).NumberFormat("#,##0.00").Fill("FFF4CE").Border(SpreadsheetBorderStyle.Thin, "242424").Align(TextAlignment.Right))).ToBytes();

        // Act
        byte[] edited = MorionDocument.EditWorkbook(baseXlsx)
            .StyleRange("Sales", "A1:A2", new SpreadsheetRangeStyleOptions { Bold = true })
            .StyleRange("Sales", "A1:A2", new SpreadsheetRangeStyleOptions { Bold = true }).ToBytes();
        WorkbookReadData read = MorionDocument.ReadWorkbook(edited);
        SpreadsheetCellData a1 = read["Sales"].GetCell("A1")!;
        SpreadsheetCellData a2 = read["Sales"].GetCell("A2")!;
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(a1.StyleIndex, a2.StyleIndex);
        Assert.AreEqual(4, a1.NumberFormatId);
        Assert.IsTrue(a1.Style?.Font?.Bold ?? false);
        Assert.AreEqual("#FFF4CE", a1.Style?.Fill?.ForegroundColor?.RgbHex);
        Assert.AreEqual("thin", a1.Style?.Border?.Left?.Style);
        Assert.AreEqual("right", a1.Style?.Alignment?.Horizontal);
    }

    /// <summary>測試於無樣式儲存格呼叫 SetCellValue 寫入 DateTime 時，應自動套用日期數值格式並可由 WorkbookReader 正確還原為日期。</summary>
    [TestMethod]
    public void Given_UnstyledCell_When_SetCellValueWithDateTime_Then_AppliesDateNumberFormatAndReadsBackAsDate()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("Dates", ws => ws.Cell("A1", c => c.Text("Header"))).ToBytes();
        var targetDate = new DateTime(2026, 7, 4);

        // Act
        byte[] edited = MorionDocument.EditWorkbook(baseXlsx).SetCellValue("Dates", "B2", targetDate).ToBytes();
        SpreadsheetCellData cell = MorionDocument.ReadWorkbook(edited)["Dates"].GetCell("B2")!;
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(SpreadsheetReadValueType.Date, cell.ValueType);
        Assert.IsTrue(cell.TryGetDateTime(out DateTime parsedDate));
        Assert.AreEqual(targetDate, parsedDate.Date);
    }

    /// <summary>測試覆寫共享公式主儲存格時，應先將所有從屬儲存格具象化為獨立公式以避免遺失計算邏輯。</summary>
    [TestMethod]
    public void Given_SharedFormulaMasterAndSlaves_When_OverwritingMasterCell_Then_MaterializesStandaloneSlaveFormulas()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("Sheet1", ws => ws
            .Cell("A1", c => c.Integer(1)).Cell("B1", c => c.Integer(10)).Cell("C1", c => c.Formula("A1+B1"))
            .Cell("A2", c => c.Integer(2)).Cell("B2", c => c.Integer(20)).Cell("C2", c => c.Formula("A2+B2"))
            .Cell("A3", c => c.Integer(3)).Cell("B3", c => c.Integer(30)).Cell("C3", c => c.Formula("A3+B3"))).ToBytes();
        byte[] withShared = MutateZipXml(baseXlsx, "xl/worksheets/sheet1.xml", doc =>
        {
            XElement f1 = doc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == "C1").Element(S + "f")!;
            f1.SetAttributeValue("t", "shared"); f1.SetAttributeValue("ref", "C1:C3"); f1.SetAttributeValue("si", "0");
            foreach (string slaveRef in SlaveRefs)
            {
                XElement slaveF = doc.Descendants(S + "c").Single(e => (string?)e.Attribute("r") == slaveRef).Element(S + "f")!;
                slaveF.Value = string.Empty; slaveF.SetAttributeValue("t", "shared"); slaveF.SetAttributeValue("si", "0");
            }
        });

        // Act
        byte[] edited = MorionDocument.EditWorkbook(withShared).SetCellValue("Sheet1", "C1", 999).ToBytes();
        WorkbookReadData read = MorionDocument.ReadWorkbook(edited);

        // Assert
        Assert.AreEqual("999", read["Sheet1"].GetCell("C1")?.RawValue);
        Assert.AreEqual("A2+B2", read["Sheet1"].GetCell("C2")?.Formula);
        Assert.AreEqual("22", read["Sheet1"].GetCell("C2")?.RawValue);
        Assert.AreEqual("A3+B3", read["Sheet1"].GetCell("C3")?.Formula);
        Assert.AreEqual("33", read["Sheet1"].GetCell("C3")?.RawValue);
    }

    /// <summary>測試呼叫 SetWatermark 時僅應更新 oddHeader，不得清除既有 oddFooter、evenHeader 與 firstHeader 設定。</summary>
    [TestMethod]
    public void Given_WorksheetWithExistingFootersAndEvenHeaders_When_SetWatermarkCalled_Then_PreservesNonOddHeaderElements()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("Report", ws => ws
            .Cell("A1", c => c.Text("Data"))
            .PageSetup(ps => ps.HeaderFooter(hf =>
            {
                hf.OddFooter = "&CPage &P of &N"; hf.EvenHeader = "&LEven Page"; hf.FirstHeader = "&RFirst Page";
            }))).ToBytes();

        // Act
        byte[] edited = MorionDocument.EditWorkbook(baseXlsx).SetWatermark("Report", "CONFIDENTIAL").ToBytes();
        ExcelPageSetupReadInfo? ps = MorionDocument.ReadWorkbook(edited)["Report"].PageSetup;
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsNotNull(ps);
        StringAssert.Contains(ps.OddHeader ?? string.Empty, "CONFIDENTIAL");
        Assert.AreEqual("&CPage &P of &N", ps.OddFooter);
        Assert.AreEqual("&LEven Page", ps.EvenHeader);
        Assert.AreEqual("&RFirst Page", ps.FirstHeader);
    }

    /// <summary>測試使用 AddSheet 新增含樞紐分析表的工作表時，應完整複製 PivotTable 與 PivotCache 並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_WorkbookEditor_When_AddSheetIncludesPivotTable_Then_CopiesPivotTableAndCacheAndValidatesWithOpenXmlSdk()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sales", ws => ws.AddHeaderRow("Region", "Amount").AddRow("North", 100).AddRow("South", 250)).ToBytes();

        // Act
        byte[] edited = MorionDocument.EditWorkbook(baseXlsx)
            .AddSheet("PivotSummary", ws => ws
                .AddHeaderRow("Region", "Amount").AddRow("North", 100).AddRow("South", 250)
                .AddPivotTable(pt => pt.Name("SalesPivot").SourceSheet("PivotSummary", "A1:B3").TargetCell("D1")
                    .AddRowField("Region").AddValueField("Amount", PivotAggregation.Sum)))
            .ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(HasZipEntry(edited, "xl/pivotTables/pivotTable1.xml"));
        Assert.IsTrue(HasZipEntry(edited, "xl/pivotCache/pivotCacheDefinition1.xml"));
        StringAssert.Contains(ReadZipEntryText(edited, "xl/workbook.xml"), "pivotCaches");
    }

    /// <summary>測試刪除含樞紐分析表的工作表時，DeleteSheet 應清除孤兒 pivotCaches 與對應快取部件並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_WorkbookWithPivotTableOnSecondSheet_When_DeleteSheetRemovesPivotSheet_Then_PrunesOrphanedPivotCaches()
    {
        // Arrange
        byte[] withPivot = MorionDocument.CreateWorkbook()
            .AddSheet("Sales", ws => ws.AddHeaderRow("Region", "Amount").AddRow("North", 100).AddRow("South", 250))
            .AddSheet("PivotTab", ws => ws.AddPivotTable(pt => pt.Name("SalesPivot").SourceSheet("Sales", "A1:B3").TargetCell("A1")
                .AddRowField("Region").AddValueField("Amount", PivotAggregation.Sum)))
            .ToBytes();

        // Act
        byte[] deleted = MorionDocument.EditWorkbook(withPivot).DeleteSheet("PivotTab").ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(deleted, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsFalse(HasZipEntry(deleted, "xl/pivotTables/pivotTable1.xml"));
        Assert.IsFalse(HasZipEntry(deleted, "xl/pivotCache/pivotCacheDefinition1.xml"));
        Assert.IsFalse(ReadZipEntryText(deleted, "xl/workbook.xml").Contains("pivotCaches", StringComparison.Ordinal));
    }

    /// <summary>測試插入列時，應同步平移 rowBreaks、凍結窗格、圖片錨點、舊版註解與 VML、執行緒註解與保護範圍座標並通過驗證。</summary>
    [TestMethod]
    public void Given_SheetWithBreaksFreezeDrawingCommentsAndProtectedRange_When_InsertRowBeforeThem_Then_ShiftsAllCoordinates()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(16, 12);
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("Main", ws => ws
            .Cell("A1", c => c.Text("Title")).Cell("B4", c => c.Text("NoteCell")).Cell("C4", c => c.Text("ThreadCell"))
            .FreezePanes(frozenRows: 3, frozenCols: 0).AddRowBreak(4)
            .AddImage(png, fromCol1Based: 2, fromRow1Based: 3, widthPx: 16, heightPx: 12)
            .AddComment("B4", "Legacy note", "Alice")
            .AddThreadedComment("C4", "Modern thread", "Bob")
            .AddProtectedRange("EditableArea", "A4:D6")).ToBytes();

        // Act
        byte[] shifted = MorionDocument.EditWorkbook(baseXlsx).InsertRow("Main", row1Based: 2, count: 2).ToBytes();
        WorksheetReadData wsRead = MorionDocument.ReadWorkbook(shifted)["Main"];
        string shiftedDrwRow = ReadZipEntryXml(shifted, "xl/drawings/drawing1.xml").Descendants(Xdr + "from").First().Element(Xdr + "row")!.Value;
        string vmlText = ReadZipEntryText(shifted, "xl/drawings/vmlDrawing1.vml");
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(shifted, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        CollectionAssert.Contains(wsRead.PageSetup!.RowBreaks.ToList(), 6);
        Assert.AreEqual(5.0, wsRead.SheetView!.YSplit);
        Assert.AreEqual("A6", wsRead.SheetView.TopLeftCell);
        Assert.AreEqual("4", shiftedDrwRow);
        Assert.AreEqual("B6", wsRead.Comments[0].CellRef);
        StringAssert.Contains(vmlText, "<x:Row>5</x:Row>");
        Assert.AreEqual("C6", wsRead.ThreadedComments[0].CellRef);
        Assert.AreEqual("A6:D8", wsRead.ProtectedRanges[0].Sqref);
    }

    #endregion

    #region WorkbookReader Style & Metadata Parity + StreamingWorkbookReader Fix

    /// <summary>測試 WorkbookReader 應完整解析字型、填滿、框線、對齊、超連結、視圖、分頁、大綱群組、隱藏欄列、sheet 狀態與 1904 日期制。</summary>
    [TestMethod]
    public void Given_RichlyStyledWorkbookWithMetadata_When_ReadWithWorkbookReader_Then_ParsesAllStyleAndWorksheetMetadata()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook().UseDate1904()
            .AddSheet("Visible", ws => ws
                .ShowGridLines(false).RightToLeft(true).ZoomScale(125).SplitPanes(2400, 1200, "C4", "bottomRight")
                .HideColumn("D").GroupColumns("B", "C", outlineLevel: 2, collapsed: false)
                .HideRow(5).GroupRows(2, 4, outlineLevel: 1, collapsed: false).OutlineOptions(summaryBelow: false, summaryRight: false)
                .Cell("A1", c => c.Text("Styled").FontName("Segoe UI").FontSize(13).Bold().Italic().Underline().Strike()
                    .FontColor("115EA3").Fill("EBF3FC").Border(SpreadsheetBorderStyle.Medium, "0F6CBD")
                    .Align(TextAlignment.Center).VAlign(VerticalAlignment.Middle).WrapText().TextRotation(45).Indent(2).ShrinkToFit())
                .Cell("A2", c => c.Date(new DateTime(2026, 8, 15)))
                .AddHyperlink("A3", "https://contoso.example/docs", "Docs", "Visit docs")
                .AddInternalLink("A4", "HiddenTab!A1", "Jump"))
            .AddSheet("HiddenTab", ws => ws.Visibility(WorksheetVisibility.VeryHidden).Cell("A1", c => c.Text("Secret")))
            .ToBytes();

        // Act
        WorkbookReadData read = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData visible = read["Visible"];
        SpreadsheetCellData a1 = visible.GetCell("A1")!;
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(read.IsDate1904);
        Assert.AreEqual(new DateTime(2026, 8, 15), visible.GetCell("A2")!.TryGetDateTime(out DateTime dt) ? dt.Date : default);
        Assert.AreEqual(WorksheetVisibility.VeryHidden, read["HiddenTab"].Visibility);
        Assert.AreEqual("Segoe UI", a1.Style?.Font?.Name);
        Assert.AreEqual(13.0, a1.Style?.Font?.SizePt);
        Assert.IsTrue(a1.Style!.Font!.Bold && a1.Style.Font.Italic && a1.Style.Font.Strike && a1.Style.Font.Underline == "single");
        Assert.AreEqual("#115EA3", a1.Style.Font.Color?.RgbHex);
        Assert.AreEqual("#EBF3FC", a1.Style.Fill?.ForegroundColor?.RgbHex);
        Assert.AreEqual("medium", a1.Style.Border?.Top?.Style);
        Assert.AreEqual(45, a1.Style.Alignment?.TextRotation);
        Assert.AreEqual(2, a1.Style.Alignment?.Indent);
        Assert.IsTrue(a1.Style.Alignment!.ShrinkToFit && a1.Style.Alignment.WrapText);
        Assert.IsFalse(visible.SheetView!.ShowGridLines);
        Assert.IsTrue(visible.SheetView.RightToLeft);
        Assert.AreEqual(125, visible.SheetView.ZoomScale);
        Assert.AreEqual("split", visible.SheetView.PaneState);
        Assert.IsTrue(visible.HiddenColumns.Contains(4) && visible.HiddenRows.Contains(5));
        Assert.AreEqual(2, visible.ColumnOutlineLevels[2]);
        Assert.AreEqual(1, visible.RowOutlineLevels[3]);
        Assert.AreEqual(2, visible.Hyperlinks.Count);
        Assert.AreEqual("https://contoso.example/docs", visible.Hyperlinks[0].Url);
        Assert.AreEqual("HiddenTab!A1", visible.Hyperlinks[1].Location);
    }

    /// <summary>測試 StreamingWorkbookReader 讀取含注音拼音（rPh）之共享字串時，應正確填充 PhoneticText 屬性。</summary>
    [TestMethod]
    public void Given_SharedStringsWithPhoneticRun_When_ReadWithStreamingWorkbookReader_Then_PopulatesPhoneticText()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("JP", ws => ws.Cell("A1", c => c.Text("東京"))).ToBytes();
        byte[] withPhonetic = MutateZipXml(baseXlsx, "xl/sharedStrings.xml", doc =>
            doc.Descendants(S + "si").First().Add(new XElement(S + "rPh", new XAttribute("sb", "0"), new XAttribute("eb", "2"), new XElement(S + "t", "トウキョウ"))));

        // Act
        string? phonetic;
        using (StreamingWorkbookReader reader = MorionDocument.OpenStreamingWorkbookReader(withPhonetic))
        {
            phonetic = reader.StreamReadRows("JP", hasHeaderRow: false).First()[0].PhoneticText;
        }

        // Assert
        Assert.AreEqual("トウキョウ", phonetic);
    }

    #endregion

    #region Enterprise SpreadsheetML Authoring & Round-Trip Features

    /// <summary>測試 Rich Text 儲存格經由 WorkbookBuilder 建立與 WorkbookTemplateEditor 編輯後，皆可無損讀回各 Run 格式並通過驗證。</summary>
    [TestMethod]
    public void Given_RichTextRunsOnBuilderAndEditor_When_WrittenAndReadBack_Then_PreservesAllRunsAndValidatesWithOpenXmlSdk()
    {
        // Arrange
        ExcelRichTextRun[] initialRuns =
        [
            new("Total ", FontName: "Calibri", FontSizePt: 11, Bold: true, ColorHex: "0F6CBD"),
            new("H2O", FontName: "Calibri", FontSizePt: 11, Italic: true, Underline: "single", VerticalAlign: "subscript")
        ];
        ExcelRichTextRun[] editedRuns = [new("Alert: ", Bold: true, Strike: true, ColorHex: "D13438"), new("Reviewed", Italic: true)];
        byte[] created = MorionDocument.CreateWorkbook().AddSheet("Notes", ws => ws.Cell("A1", c => c.RichText(initialRuns))).ToBytes();

        // Act
        byte[] edited = MorionDocument.EditWorkbook(created).SetCellRichText("Notes", "A2", editedRuns).ToBytes();
        WorksheetReadData wsRead = MorionDocument.ReadWorkbook(edited)["Notes"];
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("Total H2O", wsRead.GetCell("A1")?.AsString());
        Assert.AreEqual(2, wsRead.GetCell("A1")?.RichTextRuns?.Count);
        Assert.AreEqual("subscript", wsRead.GetCell("A1")!.RichTextRuns![1].VerticalAlign);
        Assert.AreEqual("Alert: Reviewed", wsRead.GetCell("A2")?.AsString());
        Assert.IsTrue(wsRead.GetCell("A2")!.RichTextRuns![0].Strike);
        Assert.AreEqual("#D13438", wsRead.GetCell("A2")!.RichTextRuns![0].ColorHex);
    }

    /// <summary>測試舊版註解（含富文字與 VML）及現代執行緒註解（含回覆與完成狀態）寫入與讀回皆一致且通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_LegacyAndThreadedCommentsOnBuilder_When_BuiltAndReadBack_Then_PreservesCommentsVmlPersonsAndValidates()
    {
        // Arrange
        const string rootCommentId = "{11111111-2222-4333-8444-555555555555}";
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("Review", ws => ws
            .Cell("A1", c => c.Text("Budget")).Cell("B1", c => c.Number(1500))
            .AddComment("A1", [new ExcelRichTextRun("Check ", Bold: true), new ExcelRichTextRun("Q4")], "Alice")
            .AddThreadedComment("B1", "Verify forecast", "Bob", commentId: rootCommentId)
            .AddThreadedComment("B1", "Confirmed", "Carol", parentCommentId: rootCommentId, isDone: true)).ToBytes();

        // Act
        WorksheetReadData wsRead = MorionDocument.ReadWorkbook(xlsx)["Review"];
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(HasZipEntry(xlsx, "xl/drawings/vmlDrawing1.vml") && HasZipEntry(xlsx, "xl/persons/person.xml"));
        Assert.AreEqual(1, wsRead.Comments.Count);
        Assert.AreEqual("Alice", wsRead.Comments[0].Author);
        Assert.AreEqual("Check Q4", wsRead.Comments[0].Text);
        Assert.AreEqual(2, wsRead.Comments[0].RichTextRuns?.Count);
        Assert.AreEqual(2, wsRead.ThreadedComments.Count);
        Assert.AreEqual("Bob", wsRead.ThreadedComments[0].AuthorDisplayName);
        Assert.AreEqual(rootCommentId, wsRead.ThreadedComments[1].ParentId);
        Assert.IsTrue(wsRead.ThreadedComments[1].IsDone);
    }

    /// <summary>測試透過 WorkbookTemplateEditor 新增舊版註解與執行緒註解並標記已解決後，可無損寫回並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_WorkbookTemplateEditor_When_AddingAndResolvingComments_Then_PersistsAllCommentsAndValidatesWithOpenXmlSdk()
    {
        // Arrange
        const string threadId = "{AAAAAAAA-BBBB-4CCC-8DDD-EEEEEEEEEEEE}";
        byte[] baseXlsx = MorionDocument.CreateWorkbook().AddSheet("Sheet1", ws => ws.Cell("A1", c => c.Text("Item"))).ToBytes();

        // Act
        byte[] edited = MorionDocument.EditWorkbook(baseXlsx)
            .AddComment("Sheet1", "A1", "Editor legacy note", "Dave")
            .AddThreadedComment("Sheet1", "A1", "Open discussion", "Eve", commentId: threadId)
            .ResolveThreadedComment("Sheet1", threadId, isDone: true).ToBytes();
        WorksheetReadData wsRead = MorionDocument.ReadWorkbook(edited)["Sheet1"];
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(edited, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("Editor legacy note", wsRead.Comments[0].Text);
        Assert.AreEqual("Eve", wsRead.ThreadedComments[0].AuthorDisplayName);
        Assert.IsTrue(wsRead.ThreadedComments[0].IsDone);
    }

    /// <summary>測試活頁簿保護、工作表保護、保護範圍與儲存格保護屬性（SHA-512 雜湊）寫入後可讀回並通過密碼驗證與 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_ProtectedWorkbookAndWorksheetWithCellProtection_When_BuiltAndReadBack_Then_VerifiesSha512PasswordAndValidates()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .Protect(wb => { wb.Password = "WbSecret!"; wb.SpinCount = 1000; wb.Salt = FixedSalt16; wb.LockStructure = true; wb.LockWindows = true; })
            .AddSheet("Secure", ws => ws
                .Cell("A1", c => c.Formula("10+20").Locked(false).HiddenFormula(true))
                .Protect(sp => { sp.Password = "SheetSecret!"; sp.SpinCount = 1000; sp.Salt = FixedSalt16; sp.AllowSort = true; sp.AllowAutoFilter = true; })
                .AddProtectedRange("InputBox", "B2:C5", password: "RangeSecret!", spinCount: 1000, salt: FixedSalt16))
            .ToBytes();

        // Act
        WorkbookReadData read = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData wsRead = read["Secure"];
        SpreadsheetCellData a1 = wsRead.GetCell("A1")!;
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(read.Protection!.LockStructure && read.Protection.LockWindows);
        Assert.IsTrue(MorionDocument.VerifyExcelProtectionPassword("WbSecret!", read.Protection.HashValue!, read.Protection.SaltValue!, read.Protection.SpinCount!.Value));
        Assert.IsTrue(wsRead.Protection!.IsProtected && wsRead.Protection.AllowSort && wsRead.Protection.AllowAutoFilter);
        Assert.IsTrue(MorionDocument.VerifyExcelProtectionPassword("SheetSecret!", wsRead.Protection.HashValue!, wsRead.Protection.SaltValue!, wsRead.Protection.SpinCount!.Value));
        Assert.AreEqual(1, wsRead.ProtectedRanges.Count);
        Assert.IsTrue(MorionDocument.VerifyExcelProtectionPassword("RangeSecret!", wsRead.ProtectedRanges[0].HashValue!, wsRead.ProtectedRanges[0].SaltValue!, wsRead.ProtectedRanges[0].SpinCount!.Value));
        Assert.IsFalse(a1.IsLocked);
        Assert.IsTrue(a1.IsFormulaHidden);
    }

    /// <summary>測試 SHA-512 密碼驗證於密碼錯誤、無效演算法名稱或非法 Base64 輸入時應安全回傳 false（反面測試）。</summary>
    [TestMethod]
    public void Given_ValidSha512ProtectionHash_When_VerifyingWrongPasswordOrUnsupportedAlgorithm_Then_ReturnsFalse()
    {
        // Arrange
        ExcelProtectionHash hash = ExcelProtectionHelper.HashPasswordSha512("CorrectPass", spinCount: 250, salt: FixedSalt16);

        // Act
        bool wrongPwd = MorionDocument.VerifyExcelProtectionPassword("WrongPass", hash.HashValueBase64, hash.SaltValueBase64, hash.SpinCount);
        bool wrongAlg = MorionDocument.VerifyExcelProtectionPassword("CorrectPass", hash.HashValueBase64, hash.SaltValueBase64, hash.SpinCount, "MD5");
        bool badBase64 = ExcelProtectionHelper.VerifyPasswordSha512("CorrectPass", "!!!not-base64!!!", hash.SaltValueBase64, hash.SpinCount);

        // Assert
        Assert.IsFalse(wrongPwd);
        Assert.IsFalse(wrongAlg);
        Assert.IsFalse(badBase64);
    }

    /// <summary>測試完整列印設定（縮放、奇偶首頁頁首尾、列印格線標題置中、手動分頁、列印範圍與標題列欄）寫入讀回皆一致且通過驗證。</summary>
    [TestMethod]
    public void Given_FullPrintLayoutHeadersBreaksPrintAreaAndTitles_When_BuiltAndReadBack_Then_RoundTripsAllPrintSettings()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("PrintSheet", ws => ws
            .Cell("A1", c => c.Text("Header")).Cell("D20", c => c.Integer(99))
            .AddRowBreak(10).AddColumnBreak(2).SetPrintArea("A1:D20").SetPrintTitles(repeatRows: "1:2", repeatColumns: "A:A")
            .PageSetup(ps => ps.Landscape().A4().Scale(85).PrintGridLines().PrintHeadings().CenterHorizontally().CenterVertically()
                .HeaderFooterMarginsInches(0.4, 0.45).HeaderFooter(hf =>
                {
                    hf.OddHeader = "&COddHdr"; hf.OddFooter = "&ROddFtr"; hf.EvenHeader = "&CEvenHdr";
                    hf.EvenFooter = "&LEvenFtr"; hf.FirstHeader = "&CFirstHdr"; hf.FirstFooter = "&RFirstFtr";
                }))).ToBytes();

        // Act
        WorkbookReadData read = MorionDocument.ReadWorkbook(xlsx);
        ExcelPageSetupReadInfo ps = read["PrintSheet"].PageSetup!;
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(85, ps.Scale);
        Assert.IsTrue(ps.PrintGridLines && ps.PrintHeadings && ps.HorizontalCentered && ps.VerticalCentered);
        Assert.IsTrue(ps.DifferentOddEven && ps.DifferentFirst);
        Assert.AreEqual("&COddHdr", ps.OddHeader);
        Assert.AreEqual("&LEvenFtr", ps.EvenFooter);
        Assert.AreEqual("&RFirstFtr", ps.FirstFooter);
        CollectionAssert.AreEqual(ExpectedRowBreaks, ps.RowBreaks.ToList());
        CollectionAssert.AreEqual(ExpectedColBreaks, ps.ColumnBreaks.ToList());
        Assert.AreEqual("PrintSheet!$A$1:$D$20", read.DefinedNames.Single(d => d.Name == "_xlnm.Print_Area").Formula);
        Assert.AreEqual("PrintSheet!$A:$A,PrintSheet!$1:$2", read.DefinedNames.Single(d => d.Name == "_xlnm.Print_Titles").Formula);
    }

    /// <summary>測試 Excel 表格（ListObject）含合計列、內建合計函數、自訂合計公式、計算欄公式與欄條紋時，產出合法表格 XML 並通過驗證。</summary>
    [TestMethod]
    public void Given_ExcelTableWithTotalsRowAndCalculatedColumn_When_Built_Then_EmitsCompleteTableXmlAndValidatesWithOpenXmlSdk()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("Orders", ws => ws
            .AddHeaderRow("Item", "Amount", "WithTax").AddRow("Widget", 100, 110).AddRow("Gadget", 200, 220).AddRow("Total", 300, 330)
            .AddExcelTable("OrderTbl", "A1:C4", opts =>
            {
                opts.ShowTotalsRow = true; opts.ShowColumnStripes = true;
                opts.ConfigureColumn(1, c => c.TotalsRowLabel = "Total");
                opts.ConfigureColumn(2, c => c.TotalsRowFunction = ExcelTableTotalsFunction.Sum);
                opts.ConfigureColumn(3, c =>
                {
                    c.CalculatedColumnFormula = "OrderTbl[[#This Row],[Amount]]*1.1";
                    c.TotalsRowFormula = "SUBTOTAL(109,[WithTax])";
                });
            })).ToBytes();

        // Act
        XDocument tblDoc = ReadZipEntryXml(xlsx, "xl/tables/table1.xml");
        List<XElement> cols = tblDoc.Descendants(S + "tableColumn").ToList();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("1", (string?)tblDoc.Root!.Attribute("totalsRowCount"));
        Assert.AreEqual("1", (string?)tblDoc.Root.Element(S + "tableStyleInfo")?.Attribute("showColumnStripes"));
        Assert.AreEqual("Total", (string?)cols[0].Attribute("totalsRowLabel"));
        Assert.AreEqual("sum", (string?)cols[1].Attribute("totalsRowFunction"));
        Assert.AreEqual("custom", (string?)cols[2].Attribute("totalsRowFunction"));
        Assert.AreEqual("OrderTbl[[#This Row],[Amount]]*1.1", cols[2].Element(S + "calculatedColumnFormula")?.Value);
        Assert.AreEqual("SUBTOTAL(109,[WithTax])", cols[2].Element(S + "totalsRowFormula")?.Value);
    }

    /// <summary>測試 AutoFilter 包含離散值、自訂條件、動態篩選、Top10 與巢狀 sortState 時，寫入讀回皆完整保留且通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_AutoFilterWithAllCriteriaAndSortState_When_BuiltAndReadBack_Then_RoundTripsFilterColumnsAndSortConditions()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook().AddSheet("FilterData", ws => ws
            .AddHeaderRow("Region", "Amount", "Score", "Rank").AddRow("East", 150, 88, 1).AddRow("West", 320, 95, 2)
            .AutoFilter("A1:D3", af => af
                .FilterValues(0, ExpectedRegions, includeBlanks: true)
                .CustomFilter(1, ExcelCustomFilterOperator.GreaterThanOrEqual, "100", andOperator: true, ExcelCustomFilterOperator.LessThan, "500")
                .DynamicFilter(2, ExcelDynamicFilterType.AboveAverage)
                .Top10(3, count: 5, top: true, percent: true)
                .Sort(s => s.CaseSensitive().By("B2:B3", descending: true)))).ToBytes();

        // Act
        ExcelAutoFilterReadInfo afRead = MorionDocument.ReadWorkbook(xlsx)["FilterData"].AutoFilter!;
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("A1:D3", afRead.Ref);
        Assert.AreEqual(4, afRead.FilterColumns.Count);
        Assert.IsTrue(afRead.FilterColumns[0].IncludeBlanks);
        CollectionAssert.AreEqual(ExpectedRegions, afRead.FilterColumns[0].Values.ToList());
        Assert.IsTrue(afRead.FilterColumns[1].CustomAndOperator);
        Assert.AreEqual("greaterThanOrEqual", afRead.FilterColumns[1].CustomCriteria[0].Operator);
        Assert.AreEqual("aboveAverage", afRead.FilterColumns[2].DynamicFilterType);
        Assert.AreEqual(5.0, afRead.FilterColumns[3].Top10Value);
        Assert.IsTrue(afRead.SortState!.CaseSensitive && afRead.SortState.Conditions[0].Descending);
    }

    /// <summary>測試標準進階條件格式（iconSet、top10、aboveAverage、duplicate/unique、timePeriod、blanks、begins/endsWith、stopIfTrue、自訂 cfvo）與 x14 擴充條件格式／跨表驗證皆通過 Office 2021 零錯誤驗證。</summary>
    [TestMethod]
    public void Given_CompleteStandardAndX14ConditionalFormattingAndDataValidation_When_Built_Then_EmitsValidXmlAndValidatesWithOpenXmlSdk()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Metrics", ws => ws
                .AddHeaderRow("Score", "Label", "Status").AddRow(95, "Alpha", "Open").AddRow(40, "Beta", "Closed")
                .AddConditionalFormatting("A2:A3", cf => cf
                    .IconSet(ExcelIconSetType.ThreeTrafficLights1, thresholds: [new(ExcelCfvoType.Num, "0"), new(ExcelCfvoType.Percent, "50"), new(ExcelCfvoType.Formula, "=$A$2")])
                    .Top10(rank: 2, percent: false, bottom: false, fillHex: "DFF6DD", bold: true, stopIfTrue: true)
                    .AboveAverage(above: true, equalAverage: true, fillHex: "EBF3FC")
                    .DuplicateValues(fillHex: "FDE7E9").UniqueValues(fillHex: "FFF4CE")
                    .TimePeriod(ExcelTimePeriod.ThisMonth, fillHex: "E6F2FF")
                    .ContainsBlanks(fillHex: "F3F2F1").NotContainsBlanks(fillHex: "FFFFFF")
                    .BeginsWith("Al", fillHex: "DFF6DD").EndsWith("ta", fillHex: "FFF4CE"))
                .AddExtendedConditionalFormatting("A2:A3", x => x
                    .DataBar("0F6CBD", borderColorHex: "0B5394", negativeFillColorHex: "D13438", gradient: true)
                    .WhenCrossSheetFormula("=Lookup!$A$1>0", fillHex: "FFF4CE", bold: true)
                    .IconSet("3Triangles"))
                .AddExtendedDataValidation("C2:C3", dv => dv.ListFromRange("=Lookup!$A$1:$A$2")))
            .AddSheet("Lookup", ws => ws.Cell("A1", c => c.Text("Open")).Cell("A2", c => c.Text("Closed"))).ToBytes();

        // Act
        XDocument wsDoc = ReadZipEntryXml(xlsx, "xl/worksheets/sheet1.xml");
        WorksheetReadData wsRead = MorionDocument.ReadWorkbook(xlsx)["Metrics"];
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsx, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsTrue(wsDoc.Descendants(S + "cfRule").Any(e => (string?)e.Attribute("type") == "iconSet"));
        Assert.IsTrue(wsDoc.Descendants(S + "cfRule").Any(e => (string?)e.Attribute("type") == "top10" && (string?)e.Attribute("stopIfTrue") == "1"));
        Assert.IsTrue(wsDoc.Descendants(S + "cfRule").Any(e => (string?)e.Attribute("type") == "timePeriod"));
        Assert.IsTrue(wsDoc.Descendants(X14 + "dataBar").Any() && wsDoc.Descendants(X14 + "iconSet").Any());
        Assert.AreEqual(1, wsRead.DataValidations.Count);
        Assert.IsTrue(wsRead.DataValidations[0].IsExtendedX14);
        Assert.AreEqual("Lookup!$A$1:$A$2", wsRead.DataValidations[0].Formula1);
    }

    #endregion

    #region StreamingWorkbookWriter Parity, WorkbookMerger & Boundary Tests

    /// <summary>測試 StreamingWorkbookWriter 支援自訂樣式（含去重）、欄寬、凍結窗格、AutoFilter、dimension 與動態陣列公式並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_StreamingWorkbookWriterWithStylesWidthsFreezeAutoFilterAndDynamicFormula_When_Finished_Then_RoundTripsAndValidates()
    {
        // Arrange
        var styleDef = new StreamingCellStyle
        {
            Bold = true, FontColorHex = "107C10", FillColorHex = "DFF6DD",
            NumberFormat = "#,##0.00", HorizontalAlignment = TextAlignment.Right, BorderStyle = SpreadsheetBorderStyle.Thin
        };
        var sheetOpts = new StreamingSheetOptions
        {
            ColumnWidthList = StreamColWidths, FrozenRows = 1, FrozenColumns = 1,
            AutoFilterAllWrittenRows = true, ExpectedRowCount = 3, ExpectedColumnCount = 3, ShowGridLines = false, ZoomScale = 115
        };

        // Act
        int moneyStyle;
        int dupStyle;
        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook(ms, leaveOpen: true))
            {
                moneyStyle = writer.RegisterStyle(styleDef);
                dupStyle = writer.RegisterStyle(styleDef with { });
                writer.BeginSheet("Streamed", sheetOpts, "Name", "Amount", "UniqueFormula")
                    .WriteStyledTypedRow([StreamingCellValue.FromText("Alpha"), StreamingCellValue.FromDecimal(1250.5m), StreamingCellValue.FromFormula("=UNIQUE(A2:A3)")], [-1, moneyStyle, -1])
                    .WriteStyledTypedRow([StreamingCellValue.FromText("Beta"), StreamingCellValue.FromDecimal(890.25m), StreamingCellValue.Empty], [-1, moneyStyle, -1])
                    .Finish();
            }
            bytes = ms.ToArray();
        }
        WorksheetReadData wsRead = MorionDocument.ReadWorkbook(bytes)["Streamed"];
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(moneyStyle, dupStyle);
        Assert.AreEqual(18.5, wsRead.ColumnWidths[1]);
        Assert.AreEqual(1.0, wsRead.SheetView!.YSplit);
        Assert.AreEqual(1.0, wsRead.SheetView.XSplit);
        Assert.IsFalse(wsRead.SheetView.ShowGridLines);
        Assert.AreEqual(115, wsRead.SheetView.ZoomScale);
        Assert.AreEqual("A1:C3", wsRead.AutoFilter?.Ref);
        Assert.IsTrue(wsRead.GetCell("B2")!.Style!.Font!.Bold);
        Assert.AreEqual("#DFF6DD", wsRead.GetCell("B2")!.Style!.Fill!.ForegroundColor?.RgbHex);
        Assert.IsTrue(HasZipEntry(bytes, "xl/metadata.xml"));
    }

    /// <summary>測試 CreateStreamingWorkbookTemplate 應輸出 .xltx 樣板主內容型別並通過 Office 2021 驗證。</summary>
    [TestMethod]
    public void Given_StreamingWorkbookTemplateWriter_When_Finished_Then_EmitsXltxMainContentTypeAndValidatesWithOpenXmlSdk()
    {
        // Arrange
        using var ms = new MemoryStream();

        // Act
        using (StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbookTemplate(ms, leaveOpen: true))
        {
            writer.BeginSheet("Template", "ColA").WriteRow("Value").Finish();
        }
        byte[] bytes = ms.ToArray();
        string ctXml = ReadZipEntryText(bytes, "[Content_Types].xml");
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        StringAssert.Contains(ctXml, "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml");
    }

    /// <summary>測試 StreamingWorkbookWriter 傳入未註冊之樣式索引時應拋出 ArgumentOutOfRangeException（反面測試）。</summary>
    [TestMethod]
    public void Given_StreamingWorkbookWriter_When_UnregisteredStyleIndexPassed_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        using var ms = new MemoryStream();
        using StreamingWorkbookWriter writer = MorionDocument.CreateStreamingWorkbook(ms, leaveOpen: true);
        writer.BeginSheet("Data");

        // Act
        Action act = () => writer.WriteStyledTypedRow([StreamingCellValue.FromInt64(1)], [99]);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試 WorkbookMerger 合併含舊 calcChain、執行緒註解與動態陣列公式的活頁簿時，應移除 calcChain、合併 persons 與 metadata 並通過驗證。</summary>
    [TestMethod]
    public void Given_TwoWorkbooksWithCalcChainThreadedCommentsAndDynamicArray_When_Merged_Then_RemovesCalcChainMergesPersonsAndValidates()
    {
        // Arrange
        byte[] baseWb = InjectCalcChain(MorionDocument.CreateWorkbook().AddSheet("Base", ws => ws.Cell("A1", c => c.Integer(10))).ToBytes());
        byte[] secondWb = MorionDocument.CreateWorkbook().AddSheet("Extra", ws => ws
            .Cell("A1", c => c.Integer(5)).Cell("B1", c => c.Formula("=SEQUENCE(2)")).AddThreadedComment("A1", "Merged review", "Grace")).ToBytes();

        // Act
        byte[] merged = MorionDocument.MergeWorkbooks([baseWb, secondWb]);
        WorkbookReadData read = MorionDocument.ReadWorkbook(merged);
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(merged, OoxmlDocumentKind.Spreadsheet);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.IsFalse(HasZipEntry(merged, "xl/calcChain.xml"));
        Assert.IsTrue(HasZipEntry(merged, "xl/metadata.xml") && HasZipEntry(merged, "xl/persons/person.xml"));
        Assert.AreEqual("Grace", read["Extra"].ThreadedComments[0].AuthorDisplayName);
    }

    /// <summary>測試 GroupRows 傳入超出 1..7 範圍的大綱階層時應拋出 ArgumentOutOfRangeException（邊界測試）。</summary>
    [TestMethod]
    public void Given_InvalidOutlineLevel_When_GroupRowsCalled_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook();

        // Act
        Action act = () => wb.AddSheet("Bad", ws => ws.GroupRows(2, 4, outlineLevel: 8));

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    /// <summary>測試 SetPrintTitles 未提供列標題亦未提供欄標題時應拋出 ArgumentException（反面測試）。</summary>
    [TestMethod]
    public void Given_EmptyPrintTitles_When_SetPrintTitlesCalled_Then_ThrowsArgumentException()
    {
        // Arrange
        var wb = MorionDocument.CreateWorkbook();

        // Act
        Action act = () => wb.AddSheet("Bad", ws => ws.SetPrintTitles(repeatRows: null, repeatColumns: null));

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    #endregion

    #region Local ZIP Inspection Helpers

    private static byte[] InjectCalcChain(byte[] xlsxBytes)
    {
        TemplatePackage pkg = TemplatePackage.Open(xlsxBytes, "xl/workbook.xml");
        pkg.XmlParts["xl/calcChain.xml"] = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(S + "calcChain", new XElement(S + "c", new XAttribute("r", "A2"), new XAttribute("i", "1"))));
        pkg.SetOverrideContentType("xl/calcChain.xml", "application/vnd.openxmlformats-officedocument.spreadsheetml.calcChain+xml");
        pkg.AddRelationship("xl/workbook.xml", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/calcChain", "calcChain.xml");
        return pkg.ToBytes();
    }

    private static byte[] MutateZipXml(byte[] xlsxBytes, string partPath, Action<XDocument> mutate)
    {
        TemplatePackage pkg = TemplatePackage.Open(xlsxBytes, "xl/workbook.xml");
        mutate(pkg.GetRequiredXml(partPath));
        return pkg.ToBytes();
    }

    private static bool HasZipEntry(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        return zip.Entries.Any(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
    }

    private static string ReadZipEntryText(byte[] zipBytes, string entryPath)
    {
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry entry = zip.Entries.Single(e => string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        using Stream s = entry.Open();
        using var sr = new StreamReader(s, Encoding.UTF8);
        return sr.ReadToEnd();
    }

    private static XDocument ReadZipEntryXml(byte[] zipBytes, string entryPath) =>
        XDocument.Parse(ReadZipEntryText(zipBytes, entryPath));

    #endregion
}
