using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證串流 XML 界限防護（<see cref="OoxmlXmlSecurity.LoadSecureXDocumentBounded"/>）、
/// 池化 UTF-8 串流活頁簿寫入器（<see cref="StreamingWorkbookWriter"/>）暨內建主題快速解析之正確性。
/// </summary>
[TestClass]
public sealed class StreamingAndSecurityOptimizationTests
{
    /// <summary>驗證 LoadSecureXDocumentBounded 正常解析 XML 並正確累加已讀取位元組數。</summary>
    [TestMethod]
    public void Given_ValidXmlStream_When_LoadedBounded_Then_ParsesAndUpdatesTotalBytes()
    {
        // Arrange
        byte[] xmlBytes = Encoding.UTF8.GetBytes("<root><item id=\"1\">ok</item></root>");
        using var ms = new MemoryStream(xmlBytes, writable: false);
        long totalRead = 10;

        // Act
        var doc = OoxmlXmlSecurity.LoadSecureXDocumentBounded(ms, ref totalRead, "test/part.xml", maxEntryBytes: 1024, maxTotalBytes: 2048);

        // Assert
        Assert.AreEqual("ok", doc.Root?.Element("item")?.Value);
        Assert.AreEqual(10 + xmlBytes.Length, totalRead);
    }

    /// <summary>驗證 LoadSecureXDocumentBounded 於單一部件超出上限時拋出 InvalidDataException。</summary>
    [TestMethod]
    public void Given_EntryExceedingMaxEntryBytes_When_LoadedBounded_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] xmlBytes = Encoding.UTF8.GetBytes("<root>" + new string('A', 256) + "</root>");
        using var ms = new MemoryStream(xmlBytes, writable: false);
        long totalRead = 0;

        // Act
        Action act = () => OoxmlXmlSecurity.LoadSecureXDocumentBounded(ms, ref totalRead, "big.xml", maxEntryBytes: 64, maxTotalBytes: 4096);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>驗證 LoadSecureXDocumentBounded 於累計大小超出上限時拋出 InvalidDataException。</summary>
    [TestMethod]
    public void Given_CumulativeBytesExceedingMaxTotalBytes_When_LoadedBounded_Then_ThrowsInvalidDataException()
    {
        // Arrange
        byte[] xmlBytes = Encoding.UTF8.GetBytes("<root><item>payload</item></root>");
        using var ms = new MemoryStream(xmlBytes, writable: false);
        long totalRead = 90;

        // Act
        Action act = () => OoxmlXmlSecurity.LoadSecureXDocumentBounded(ms, ref totalRead, "second.xml", maxEntryBytes: 1024, maxTotalBytes: 100);

        // Assert
        Assert.ThrowsException<InvalidDataException>(act);
    }

    /// <summary>驗證 StreamingWorkbookWriter UTF-8 直寫器處理特殊跳脫、空白保留、非法控制字元、全型別與 OpenXmlValidator 零錯誤。</summary>
    [TestMethod]
    public void Given_AllCellTypesAndSpecialXmlStrings_When_WrittenWithStreamingWriter_Then_ValidAndRoundTripsExactly()
    {
        // Arrange
        using var ms = new MemoryStream();
        var sheetOpts = new StreamingSheetOptions
        {
            FrozenRows = 1,
            AutoFilterAllWrittenRows = true,
            ColumnWidthList = [20.0, 14.0, 14.0, 14.0, 10.0, 14.0, 18.0]
        };

        // Act
        using (StreamingWorkbookWriter writer = StreamingWorkbookWriter.Create(ms, leaveOpen: true))
        {
            int boldStyle = writer.RegisterStyle(new StreamingCellStyle { Bold = true, FillColorHex = "EBF3FC" });
            writer.BeginSheet("UTF8Test", sheetOpts, "Text", "Int", "Double", "Decimal", "Bool", "Date", "Formula");
            writer.WriteTypedRow(
                StreamingCellValue.FromText("  A&B <C> \"D\" \u0007  "),
                StreamingCellValue.FromInt64(42),
                StreamingCellValue.FromDouble(3.14159),
                StreamingCellValue.FromDecimal(1234.56m),
                StreamingCellValue.FromBoolean(true),
                StreamingCellValue.FromDate(new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Utc)),
                StreamingCellValue.FromFormula("B2*2"));
            writer.WriteStyledTypedRow(
                [
                    StreamingCellValue.FromText("NaNRow"),
                    StreamingCellValue.FromInt64(-7),
                    StreamingCellValue.FromDouble(double.NaN),
                    StreamingCellValue.Empty,
                    StreamingCellValue.FromBoolean(false),
                    StreamingCellValue.Empty,
                    StreamingCellValue.FromFormula("UNIQUE(A2:A2)")
                ],
                [boldStyle, -1, -1, boldStyle, -1, -1, -1]);
            writer.Finish();
        }

        byte[] xlsxBytes = ms.ToArray();
        var sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(xlsxBytes, OoxmlDocumentKind.Spreadsheet);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsxBytes);
        WorksheetReadData ws = wb.Sheets[0];

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual("  A&B <C> \"D\"   ", ws.GetCell("A2")?.RawValue);
        Assert.AreEqual(42L, ws.GetCell(2, 2)?.TryGetInt64(out long iVal) == true ? iVal : -1L);
        Assert.AreEqual(true, ws.GetCell("E2")?.TryGetBoolean(out bool bVal) == true && bVal);
        Assert.AreEqual("#NUM!", ws.GetCell("C3")?.RawValue);
        Assert.AreEqual(SpreadsheetReadValueType.Error, ws.GetCell("C3")?.ValueType);
        Assert.AreEqual("B2*2", ws.GetCell("G2")?.Formula);
        Assert.AreEqual(3, ws.Rows.Count);
        Assert.AreEqual("A1:G3", ws.AutoFilter?.Ref);
        Assert.IsTrue(ws.CellLookup.ContainsKey("A2"));

        using StreamingWorkbookReader sr = StreamingWorkbookReader.Open(xlsxBytes);
        var streamed = sr.StreamReadRows("UTF8Test", hasHeaderRow: true).ToList();
        Assert.AreEqual(2, streamed.Count);
        Assert.AreEqual("  A&B <C> \"D\"   ", streamed[0]["Text"].AsString());
    }

    /// <summary>驗證 WordDocumentBuilder.WithTheme 以內建預設名稱載入成功且不依賴檔案系統。</summary>
    [TestMethod]
    public void Given_BuiltinThemePresetName_When_AppliedToWordBuilder_Then_ProducesValidDocx()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithTheme("FluentLight")
            .AddHeading("Preset Theme Check", 1)
            .AddParagraph("Body text")
            .ToBytes();
        // Act
        var sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }
}
