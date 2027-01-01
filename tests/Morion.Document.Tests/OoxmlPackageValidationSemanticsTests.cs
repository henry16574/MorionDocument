using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Equations;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Spreadsheet;
using Morion.Document.Templates;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 Cycle 2 輪換稽核所修復之 Morion.Document 跨套件門面與橋接層 8 項缺陷（#32–#39）。
/// </summary>
[TestClass]
public sealed class OoxmlPackageValidationSemanticsTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>
    /// 驗證試算表條件式格式範圍內含文字 NaN/Infinity 與極端值（±1e308）時匯出 PDF 不拋出色彩正規化例外。
    /// </summary>
    [TestMethod]
    public void Given_SpreadsheetWithNaNTextAndExtremeValuesInConditionalFormatting_When_ExportedToPdf_Then_SucceedsCleanly()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("CFExtreme", ws =>
            {
                ws.Cell("A1", c => c.Text("Metric"));
                ws.Cell("A2", c => c.Text("NaN"));
                ws.Cell("A3", c => c.Text("Infinity"));
                ws.Cell("A4", c => c.Number(-1e308));
                ws.Cell("A5", c => c.Number(1e308));
                ws.AddConditionalFormatting("A2:A5", cf => cf.ColorScale2("FF0000", "00FF00").DataBar("0F6CBD"));
            })
            .ToBytes();

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(xlsx);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        Assert.IsTrue(pdfBytes.Length > 100);
        StringAssert.Contains(text, "CFExtreme");
    }

    /// <summary>
    /// 驗證 1904 日期系統序號大於 2957003（會溢位 DateTime.MaxValue）時安全回退，且邊界值 2957003 正確格式化為 9999-12-31。
    /// </summary>
    [TestMethod]
    public void Given_Date1904SerialAboveMaxAndAtBoundary_When_FormattingNumeric_Then_FallsBackWithoutOverflowAndFormatsMaxDate()
    {
        // Arrange
        var customFmts = new Dictionary<int, string>();

        // Act
        string overflowFormatted = OoxmlSpreadsheetNumberFormatter.FormatNumeric(2958000.0, 14, customFmts, isDate1904: true);
        string boundaryFormatted = OoxmlSpreadsheetNumberFormatter.FormatNumeric(2957003.0, 14, customFmts, isDate1904: true);

        // Assert
        Assert.AreEqual("2958000", overflowFormatted);
        Assert.AreEqual("9999-12-31", boundaryFormatted);
    }

    /// <summary>
    /// 驗證 Word 目錄含 PAGEREF 功能變數與已刪除追蹤文字時匯出 PDF 保留快取頁碼且不誤替換為 {PageNumber}。
    /// </summary>
    [TestMethod]
    public void Given_WordTocWithPageRefFieldAndDeletedRun_When_ExportedToPdf_Then_PreservesCachedPageNumberAndExcludesDeletedText()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddHeading("Chapter One", 1)
            .ToBytes();
        byte[] tocDocx = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement body = doc.Root!.Element(W + "body")!;
            XElement tocEntry = new(W + "p",
                new XElement(W + "pPr", new XElement(W + "pStyle", new XAttribute(W + "val", "TOC1"))),
                new XElement(W + "r", new XElement(W + "t", "Executive Overview")),
                new XElement(W + "del", new XAttribute(W + "id", "1"), new XAttribute(W + "author", "Aud"),
                    new XElement(W + "r", new XElement(W + "t", "RemovedTocNoise"))),
                new XElement(W + "r", new XElement(W + "tab")),
                new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "begin"))),
                new XElement(W + "r", new XElement(W + "instrText", " PAGEREF _Toc999 \\h ")),
                new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "separate"))),
                new XElement(W + "r", new XElement(W + "t", "7")),
                new XElement(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", "end"))));
            XElement sdt = new(W + "sdt",
                new XElement(W + "sdtPr", new XElement(W + "tag", new XAttribute(W + "val", "morion:toc:static"))),
                new XElement(W + "sdtContent", tocEntry));
            body.AddFirst(sdt);
        });

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(tocDocx);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(text, "Executive Overview");
        StringAssert.Contains(text, "7");
        Assert.IsFalse(text.Contains("{PageNumber}", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("RemovedTocNoise", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 Flat OPC Word XML 內文提及 "%PDF-1.7" 時不會被 DocumentCSharpExporter 誤判為 PDF 而正確轉為 Word C# 程式碼。
    /// </summary>
    [TestMethod]
    public void Given_FlatOpcWordXmlMentioningPdfHeader_When_ConvertToCSharp_Then_RoutesToWordExporter()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddParagraph("Header check: %PDF-1.7 signature inside Flat OPC body.")
            .ToBytes();
        string flatOpcXml = FlatOpcXmlConverter.ToFlatOpcXml(docx);
        byte[] flatOpcBytes = Encoding.UTF8.GetBytes(flatOpcXml);

        // Act
        DocumentCSharpExportResult result = DocumentCSharpExporter.ConvertToCSharp(flatOpcBytes);

        // Assert
        StringAssert.Contains(result.Code, "CreateWord");
        StringAssert.Contains(result.Code, "%PDF-1.7");
    }

    /// <summary>
    /// 驗證 PDF 含垂直合併格線表格與同高旁白自由文字時，反轉為活頁簿維持表格列連續而不將自由文字插入合併區間內。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithMergedGridTableAndSideFreeText_When_ConvertingToWorkbook_Then_PreservesContiguousMergedRows()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .AddPage(PdfPageSize.A4Portrait, page =>
            {
                page.AddTable(t => t
                    .WidthPercent(60.0)
                    .AddHeaderRow(r => r.AddCell("Group").AddCell("Item"))
                    .AddRow(r => r.AddCell("Alpha", c => c.RowSpan(2)).AddCell("RowOne"))
                    .AddRow(r => r.AddCell("RowTwo")));
                page.AddPositionedText(430.0, 95.0, 140.0, 20.0, "SideMarginNote", 10.0);
            })
            .ToBytes();

        // Act
        byte[] xlsxBytes = MorionDocument.ConvertPdfToWorkbook(pdfBytes);
        WorkbookReadData read = MorionSpreadsheet.Read(xlsxBytes);

        // Assert
        Assert.AreEqual(1, read.Sheets.Count);
        var sheet = read.Sheets[0];
        var textsByRow = sheet.Rows
            .Select(r => string.Join("|", r.Cells.Select(c => c.AsString())))
            .ToList();
        int rowOneIdx = textsByRow.FindIndex(r => r.Contains("RowOne", StringComparison.Ordinal));
        int rowTwoIdx = textsByRow.FindIndex(r => r.Contains("RowTwo", StringComparison.Ordinal));
        Assert.IsTrue(rowOneIdx >= 0 && rowTwoIdx == rowOneIdx + 1,
            $"Table rows must stay contiguous, got: {string.Join(" ; ", textsByRow)}");
    }

    /// <summary>
    /// 驗證試算表匯出 PDF 略過共享字串與內嵌字串之 rPh 注音、不把彩色頁首誤當浮水印，且正確解析 XSD 布林值（date1904="true"、b val="0"）。
    /// </summary>
    [TestMethod]
    public void Given_SpreadsheetWithFuriganaColoredHeaderAndXsdBools_When_ExportedToPdf_Then_ExcludesFuriganaAndFalseWatermark()
    {
        // Arrange
        byte[] baseXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("ParitySheet", ws =>
            {
                ws.Cell("A1", c => c.Text("SharedPlaceholder"));
                ws.Cell("B1", c => c.Text("InlinePlaceholder"));
                ws.Cell("C1", c => c.Number(1.0).NumberFormat("yyyy-mm-dd"));
            })
            .ToBytes();
        byte[] patched = PatchZipArchive(baseXlsx, archive =>
        {
            PatchArchiveXml(archive, "xl/workbook.xml", wbDoc =>
            {
                XElement wbPr = wbDoc.Root!.Element(S + "workbookPr") ?? new XElement(S + "workbookPr");
                if (wbPr.Parent is null) wbDoc.Root!.AddFirst(wbPr);
                wbPr.SetAttributeValue("date1904", "true");
            });
            PatchArchiveXml(archive, "xl/worksheets/sheet1.xml", wsDoc =>
            {
                XElement c2 = wsDoc.Descendants(S + "c").First(e => (string?)e.Attribute("r") == "B1");
                c2.SetAttributeValue("t", "inlineStr");
                c2.RemoveNodes();
                c2.Add(new XElement(S + "is",
                    new XElement(S + "t", "大阪"),
                    new XElement(S + "rPh", new XAttribute("sb", "0"), new XAttribute("eb", "2"),
                        new XElement(S + "t", "オオサカ"))));

                wsDoc.Root!.Add(new XElement(S + "headerFooter",
                    new XElement(S + "oddHeader", "&L&K0F6CBDColoredHeaderOnly&RPage &P")));
            });
            if (archive.Entries.Any(e => e.FullName.Equals("xl/sharedStrings.xml", StringComparison.OrdinalIgnoreCase)))
            {
                PatchArchiveXml(archive, "xl/sharedStrings.xml", sstDoc =>
                {
                    XElement? firstSi = sstDoc.Descendants(S + "si").FirstOrDefault();
                    if (firstSi is not null)
                    {
                        firstSi.RemoveNodes();
                        firstSi.Add(new XElement(S + "t", "東京"));
                        firstSi.Add(new XElement(S + "rPh", new XAttribute("sb", "0"), new XAttribute("eb", "2"),
                            new XElement(S + "t", "トウキョウ")));
                    }
                });
            }
        });

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(patched);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(text, "大阪");
        StringAssert.Contains(text, "1904-01-02");
        Assert.IsFalse(text.Contains("オオサカ", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("トウキョウ", StringComparison.Ordinal));
        Assert.IsFalse(text.Contains("ColoredHeaderOnly", StringComparison.Ordinal));
    }

    /// <summary>
    /// 驗證 Word 匯出 PDF 忽略 sectPrChange 與 numId="0"、匯出同段落全部有效方程式並排除已刪除方程式、且不讓孤立 vMerge 或超大 gridSpan 破壞表格欄位。
    /// </summary>
    [TestMethod]
    public void Given_WordWithTwoEquationsDeletedMathNumIdZeroAndOrphanVMerge_When_ExportedToPdf_Then_PreservesAllValidContent()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddParagraph("PlainParagraphNumZero")
            .ToBytes();
        XElement eq1 = OmmlXmlCodec.ParseLatexToOmmlDirect("a+b", MathDisplayMode.Inline);
        XElement eq2 = OmmlXmlCodec.ParseLatexToOmmlDirect("c+d", MathDisplayMode.Inline);
        XElement delEq = OmmlXmlCodec.ParseLatexToOmmlDirect("z+q", MathDisplayMode.Inline);
        byte[] patched = PatchZipXmlEntry(baseDocx, "word/document.xml", doc =>
        {
            XElement body = doc.Root!.Element(W + "body")!;
            XElement firstP = body.Element(W + "p")!;
            firstP.AddFirst(new XElement(W + "pPr",
                new XElement(W + "numPr",
                    new XElement(W + "ilvl", new XAttribute(W + "val", "0")),
                    new XElement(W + "numId", new XAttribute(W + "val", "0")))));

            XElement mathP = new(W + "p",
                eq1,
                new XElement(W + "r", new XElement(W + "t", " and ")),
                eq2,
                new XElement(W + "del", new XAttribute(W + "id", "2"), new XAttribute(W + "author", "Aud"), delEq));

            XElement tbl = new(W + "tbl",
                new XElement(W + "tblGrid",
                    new XElement(W + "gridCol", new XAttribute(W + "w", "3000")),
                    new XElement(W + "gridCol", new XAttribute(W + "w", "3000"))),
                new XElement(W + "tr",
                    new XElement(W + "tc",
                        new XElement(W + "tcPr", new XElement(W + "vMerge")),
                        new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "OrphanCell")))),
                    new XElement(W + "tc",
                        new XElement(W + "tcPr", new XElement(W + "gridSpan", new XAttribute(W + "val", "9999999999"))),
                        new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", "RightColText"))))));

            firstP.AddAfterSelf(mathP, tbl);
        });

        // Act
        byte[] pdfBytes = OoxmlPdfExporter.ConvertToPdf(patched);
        string text = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        StringAssert.Contains(text, "PlainParagraphNumZero");
        StringAssert.Contains(text, "a+b");
        StringAssert.Contains(text, "c+d");
        Assert.IsFalse(text.Contains("z+q", StringComparison.Ordinal));
        StringAssert.Contains(text, "OrphanCell");
        StringAssert.Contains(text, "RightColText");
    }

    /// <summary>
    /// 驗證 MorionDocument.ExtractTheme(Stream) 與非同步串流入口在輸入超過 256 MiB 上限時即時拋出 InvalidDataException。
    /// </summary>
    [TestMethod]
    public async Task Given_OversizedStreamOver256MiB_When_CallingSyncThemeAndAsyncPdfReverse_Then_ThrowsInvalidDataException()
    {
        // Arrange
        long overLimit = OoxmlXmlSecurity.DefaultMaxTotalUncompressedBytes + 4096L;
        using var syncStream = new NonAllocatingOversizedStream(overLimit);
        using var asyncStream = new NonAllocatingOversizedStream(overLimit);

        // Act
        Action syncAct = () => MorionDocument.ExtractTheme(syncStream);
        Func<Task> asyncAct = () => MorionDocument.ConvertPdfToWordAsync(asyncStream);

        // Assert
        Assert.ThrowsException<InvalidDataException>(syncAct);
        await Assert.ThrowsExceptionAsync<InvalidDataException>(asyncAct);
    }

    private sealed class NonAllocatingOversizedStream(long length) : Stream
    {
        private long _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => _position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = length - _position;
            if (remaining <= 0) return 0;
            int toRead = (int)Math.Min(count, remaining);
            Array.Clear(buffer, offset, toRead);
            _position += toRead;
            return toRead;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] PatchZipXmlEntry(byte[] zipBytes, string entryPath, Action<XDocument> mutator) =>
        PatchZipArchive(zipBytes, archive => PatchArchiveXml(archive, entryPath, mutator));

    private static void PatchArchiveXml(ZipArchive archive, string entryPath, Action<XDocument> mutator)
    {
        ZipArchiveEntry entry = archive.Entries.First(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryPath, StringComparison.OrdinalIgnoreCase));
        XDocument doc;
        using (Stream s = entry.Open()) doc = XDocument.Load(s);
        mutator(doc);
        entry.Delete();
        using Stream outStream = archive.CreateEntry(entryPath).Open();
        doc.Save(outStream);
    }

    private static byte[] PatchZipArchive(byte[] zipBytes, Action<ZipArchive> mutator)
    {
        using var ms = new MemoryStream();
        ms.Write(zipBytes, 0, zipBytes.Length);
        ms.Position = 0;
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Update, leaveOpen: true))
        {
            mutator(archive);
        }

        return ms.ToArray();
    }
}
