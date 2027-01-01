using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Spreadsheet.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Spreadsheet</c> 公式 <c>TEXT()</c> 語系標記回歸修正、<c>ExcelRichImageDefinition.AltText</c> 同步回歸、
/// <see cref="A1Notation"/> / <see cref="A1Range"/> 熱路徑零配置以及 <see cref="MorionSpreadsheet"/> 完整正反面測試。
/// </summary>
[TestClass]
public sealed class SpreadsheetStandaloneComprehensiveFeatureTests
{
    /// <summary>
    /// 測試 Excel <c>TEXT()</c> 公式搭配十六進位 LCID（如 <c>[$€-407]</c>）與 BCP-47 語系（如 <c>[$-de-DE]</c>）時應輸出正確的語系千分位、小數點與月份名稱（正面回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_FormulaWithLcidAndBcp47LocaleTags_When_EvaluatedByTextFunction_Then_FormatsLocalizedSeparatorsAndMonthNames()
    {
        // Arrange
        byte[] xlsx = MorionSpreadsheet.Create()
            .AddSheet("LocaleSheet", ws =>
            {
                ws.Cell("A1", c => c.Formula("=TEXT(1234.5, \"[$€-407]#,##0.00\")"));
                ws.Cell("A2", c => c.Formula("=TEXT(1234.5, \"[$-de-DE]#,##0.00\")"));
                ws.Cell("A3", c => c.Formula("=TEXT(DATE(2026,1,15), \"[$-de-DE]mmmm\")"));
                ws.Cell("A4", c => c.Formula("=TEXT(1234.5, \"[$-0409]#,##0.00\")"));
            })
            .ToBytes();

        // Act
        WorkbookReadData read = MorionSpreadsheet.Read(xlsx);
        WorksheetReadData sheet = read.GetSheet("LocaleSheet");

        // Assert
        Assert.AreEqual("€1.234,50", sheet.GetCell("A1")!.RawValue);
        Assert.AreEqual("1.234,50", sheet.GetCell("A2")!.RawValue);
        Assert.AreEqual("Januar", sheet.GetCell("A3")!.RawValue);
        Assert.AreEqual("1,234.50", sheet.GetCell("A4")!.RawValue);
    }

    /// <summary>
    /// 測試 <c>TEXT()</c> 公式遇到未知語系代碼與負數日期時應安全退回預設分隔符或回傳錯誤碼（反面回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_UnknownLocaleTagOrNegativeSerialDateInTextFormula_When_Evaluated_Then_FallsBackOrReturnsValueError()
    {
        // Arrange
        byte[] xlsx = MorionSpreadsheet.Create()
            .AddSheet("Fallback", ws => ws.Cell("A1", c => c.Formula("=TEXT(1234.5, \"[$-xx-INVALID]#,##0.00\")")))
            .ToBytes();

        // Act
        WorkbookReadData read = MorionSpreadsheet.Read(xlsx);
        FormulaValue direct = MorionSpreadsheet.EvaluateFormula(read, "Fallback", "=TEXT(-5, \"[$-0407]yyyy-mm-dd\")");

        // Assert
        Assert.AreEqual("1,234.50", read.GetSheet("Fallback").GetCell("A1")!.RawValue);
        Assert.IsTrue(direct.IsError);
    }

    /// <summary>
    /// 測試修改 <see cref="ExcelRichImageDefinition.AltText"/> 屬性後寫入工作簿時，<c>rdrichvalue.xml</c> 的替代文字與 <c>Text</c> 欄位應同步生效（正面回歸測試）
    /// </summary>
    [TestMethod]
    public void Given_MutatedExcelRichImageAltText_When_WorkbookSerialized_Then_SyncsUpdatedAltTextIntoRichValueXml()
    {
        // Arrange
        byte[] tinyPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        var wb = MorionSpreadsheet.Create();
        wb.WithRichData(rd =>
        {
            int vm = rd.AddOfflineImageRecord("media/wafer_chip.png", tinyPng, "InitialAlt");
            rd.WebImages[0].AltText = "UpdatedWaferAltText";
            _ = vm;
        });
        wb.AddSheet("Img", ws => ws.Cell("A1", c => c.Text("Placeholder")));

        // Act
        byte[] xlsx = wb.ToBytes();
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        ZipArchiveEntry? rvEntry = zip.GetEntry("xl/richData/rdrichvalue.xml");
        using var sr = new StreamReader(rvEntry!.Open());
        string rvXml = sr.ReadToEnd();

        // Assert
        Assert.IsNotNull(rvEntry);
        StringAssert.Contains(rvXml, "UpdatedWaferAltText");
        Assert.IsFalse(rvXml.Contains("InitialAlt", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試 <see cref="A1Range.TryParse(ReadOnlySpan{char}, out A1Range)"/> 與 <see cref="A1Range.TryFormat"/> 於暖機後達成 0 bytes 託管配置（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidA1RangeSpan_When_TryParseAndTryFormatAfterWarmup_Then_FormatsExactRangeWithZeroAllocation()
    {
        // Arrange
        ReadOnlySpan<char> input = "$B$2:$D$10".AsSpan();
        Span<char> buffer = stackalloc char[32];
        _ = A1Range.TryParse(input, out A1Range warmup);
        _ = warmup.TryFormat(buffer, out _, default, null);

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        bool parsed = A1Range.TryParse(input, out A1Range range);
        bool shiftedOk = range.TryOffset(2, 1, out A1Range shifted);
        A1Range clamped = shifted.WithoutSheet().ClampToBounds(8, 4);
        bool formatted = clamped.TryFormat(buffer, out int written, default, null);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Assert
        Assert.IsTrue(parsed);
        Assert.IsTrue(shiftedOk);
        Assert.IsTrue(formatted);
        Assert.IsTrue(written > 0);
        Assert.AreEqual(0L, allocated, "A1Range 解析、位移與 Span 格式化熱路徑於暖機後必須為 0 B 配置。");
    }

    /// <summary>
    /// 測試 <see cref="A1Range.TryFormat"/> 目標緩衝區不足與 <see cref="A1Notation"/> 越界座標時應回傳 false 且維持 0 B 配置（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_UndersizedSpanOrOutOfBoundsA1Address_When_A1RangeTryFormatAndA1NotationValidated_Then_ReturnsFalseWithZeroAllocation()
    {
        // Arrange
        A1Range range = A1Notation.ParseRange("Sheet1!$AA$100:$AZ$200");
        Span<char> tiny = stackalloc char[2];
        _ = range.TryFormat(tiny, out _, default, null);
        _ = A1Notation.TryColumnNameToIndex("XFE".AsSpan(), out _);

        long before = GC.GetAllocatedBytesForCurrentThread();

        // Act
        bool fmtOk = range.TryFormat(tiny, out int written, default, null);
        bool colOk = A1Notation.TryColumnNameToIndex("XFE".AsSpan(), out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        bool validCell = A1Notation.IsValidCellAddress("XFE1");
        bool validRange = A1Notation.IsValidRange("A0:B2");

        // Assert
        Assert.IsFalse(fmtOk);
        Assert.AreEqual(0, written);
        Assert.IsFalse(colOk);
        Assert.AreEqual(0L, allocated);
        Assert.IsFalse(validCell);
        Assert.IsFalse(validRange);
    }

    /// <summary>
    /// 測試 <see cref="A1Notation"/> 多重範圍解析、<see cref="A1CellAddress"/> 絕對與相對轉換以及 <see cref="A1MultiRange.Contains"/>（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_MultiRangeAndCellAddress_When_ParsedAndConvertedBetweenRelativeAndAbsolute_Then_MatchesExpectedCoordinates()
    {
        // Arrange
        const string multiText = "A1:B2 D4:E5";

        // Act
        bool cellOk = A1Notation.TryParseCell("C3", out A1CellAddress c3);
        A1CellAddress absC3 = c3.ToAbsolute();
        A1CellAddress relC3 = absC3.ToRelative();
        A1CellAddress mixedC3 = relC3.WithAbsolute(isAbsoluteRow: false, isAbsoluteColumn: true);
        bool multiOk = A1Notation.TryParseMultiRange(multiText, out A1MultiRange? multi);

        // Assert
        Assert.IsTrue(cellOk);
        Assert.AreEqual("$C$3", absC3.ToString());
        Assert.AreEqual("C3", relC3.ToString());
        Assert.AreEqual("$C3", mixedC3.ToString());
        Assert.IsTrue(multiOk);
        Assert.IsNotNull(multi);
        Assert.IsTrue(multi.Contains(A1Notation.ParseCell("B2")));
        Assert.IsTrue(multi.Contains(A1Notation.ParseCell("D4")));
        Assert.IsFalse(multi.Contains(c3));
    }

    /// <summary>
    /// 測試 <see cref="MorionSpreadsheet"/> 串流寫入讀取、範圍讀取、列映射、公式重算、合併及匯出 HTML / C# 檔案（正面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_StreamingAndStandardWorkbooks_When_ProcessedViaMorionSpreadsheetFacade_Then_RoundTripsDataFormulasHtmlAndCSharp()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-sheet-cov-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string streamXlsx = Path.Combine(tempDir, "streamed.xlsx");
        string secondXlsx = Path.Combine(tempDir, "second.xlsx");
        string evalOutXlsx = Path.Combine(tempDir, "evaluated.xlsx");
        string mergedSync = Path.Combine(tempDir, "merged-sync.xlsx");
        string mergedAsync = Path.Combine(tempDir, "merged-async.xlsx");
        string htmlSync = Path.Combine(tempDir, "sheet-sync.html");
        string htmlAsync = Path.Combine(tempDir, "sheet-async.html");
        string csSync = Path.Combine(tempDir, "sheet-sync.cs");
        string csAsync = Path.Combine(tempDir, "sheet-async.cs");

        try
        {
            // Act
            using (StreamingWorkbookWriter sw = MorionSpreadsheet.CreateStreamingWriter(streamXlsx))
            {
                sw.BeginSheet("Orders");
                sw.WriteHeaderRow(["Code", "Qty"]);
                sw.WriteRowValues(new object?[] { "SKU-1", 15 });
                sw.WriteRowValues(new object?[] { "SKU-2", 25 });
            }

            MorionSpreadsheet.Create()
                .AddSheet("Analytics", ws =>
                {
                    ws.AddRow("Score");
                    ws.AddRow(80);
                    ws.Cell("A3", c => c.Formula("=A2+20"));
                    ws.AddConditionalFormatting("A2:A3", cf => cf.ContainsText("80").StopIfTrue());
                    ws.AddDataValidation("B2:B5", dv => dv.Date(ConditionalOperator.Between, "2026-01-01", "2026-12-31"));
                    ws.AddDataValidation("C2:C5", dv => dv.Time(ConditionalOperator.GreaterThanOrEqual, "08:00"));
                })
                .Save(secondXlsx);

            int streamedRows = 0;
            using (StreamingWorkbookReader sr = MorionSpreadsheet.OpenStreamingReader(streamXlsx))
            {
                foreach (var _ in sr.StreamReadRows("Orders", hasHeaderRow: false))
                {
                    streamedRows++;
                }
            }

            IReadOnlyList<string> mapped = MorionSpreadsheet.ReadRows(
                streamXlsx,
                "Orders",
                row =>
                {
                    SpreadsheetCellData? qtyCell = row.GetCellByColumn("B");
                    int qtyVal = qtyCell is not null && qtyCell.TryGetInt32(out int parsedQ) ? parsedQ : 0;
                    return $"{row.GetCellByHeader("Code")?.RawValue}:{qtyVal}";
                });
            SpreadsheetRangeReadData rangeSync = MorionSpreadsheet.ReadRange(streamXlsx, "Orders!A1:B3");
            SpreadsheetRangeReadData rangeAsync = await MorionSpreadsheet.ReadRangeAsync(streamXlsx, "Orders!A2:B3");
            MorionSpreadsheet.EvaluateWorkbookFormulasToFile(secondXlsx, evalOutXlsx);
            string prefixed = MorionSpreadsheet.AddFormulaCompatibilityPrefixes("=XLOOKUP(A1,B1:B5,C1:C5)");
            MorionSpreadsheet.MergeToFile([streamXlsx, evalOutXlsx], mergedSync);
            await MorionSpreadsheet.MergeToFileAsync([streamXlsx, evalOutXlsx], mergedAsync);
            MorionSpreadsheet.SaveAsHtml(mergedSync, htmlSync);
            await MorionSpreadsheet.SaveAsHtmlAsync(mergedAsync, htmlAsync);
            var cs1 = MorionSpreadsheet.SaveAsCSharp(mergedSync, csSync);
            var cs2 = await MorionSpreadsheet.SaveAsCSharpAsync(mergedAsync, csAsync);

            // Assert
            Assert.AreEqual(3, streamedRows);
            Assert.AreEqual(2, mapped.Count);
            Assert.AreEqual("SKU-1:15", mapped[0]);
            Assert.AreEqual(3, rangeSync.RowCount);
            Assert.AreEqual(2, rangeAsync.RowCount);
            StringAssert.Contains(prefixed, "_xlfn.XLOOKUP");
            Assert.AreEqual(2, MorionSpreadsheet.Read(mergedAsync).Sheets.Count);
            StringAssert.Contains(File.ReadAllText(htmlSync), "SKU-1");
            StringAssert.Contains(File.ReadAllText(htmlAsync), "100");
            Assert.IsTrue(File.Exists(csSync) && cs1.Code.Length > 50);
            Assert.IsTrue(File.Exists(csAsync) && cs2.Code.Length > 50);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
