using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Core;
using Morion.Document.Markdown.Core.Syntax;
using Morion.Document.Pdf;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 針對 <c>Morion.Document.Markdown</c> 交叉稽核發現之雙欄 PDF 閱讀順序、被拒格線文字遺失、Word 清單邊界與 numId=0、Flat OPC 偵測、含空白圖片路徑與活頁簿公式過濾之回歸單元測試。
/// </summary>
[TestClass]
public sealed class MarkdownBridgeRotatedAuditRegressionTests
{
    private static readonly byte[] MinimalPngBytes =
        Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    /// <summary>初始化圖形提供者。</summary>
    [TestInitialize]
    public void Setup()
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
    }

    /// <summary>測試雙欄排版 PDF 轉 Markdown 時，應保持先完整左欄（L1, L2, L3）再右欄（R1, R2, R3）之閱讀順序而非逐行交錯。</summary>
    [TestMethod]
    public void Given_TwoColumnPdf_When_ConvertToMarkdown_Then_PreservesColumnByColumnReadingOrder()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .AddPage(PdfPageSize.A4Portrait, page =>
            {
                page.AddPositionedText(40, 60, 200, 18, "LeftColLine1", 11, false, "000000");
                page.AddPositionedText(40, 82, 200, 18, "LeftColLine2", 11, false, "000000");
                page.AddPositionedText(40, 104, 200, 18, "LeftColLine3", 11, false, "000000");
                page.AddPositionedText(320, 60, 200, 18, "RightColLine1", 11, false, "000000");
                page.AddPositionedText(320, 82, 200, 18, "RightColLine2", 11, false, "000000");
                page.AddPositionedText(320, 104, 200, 18, "RightColLine3", 11, false, "000000");
            })
            .ToBytes();

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(
            pdfBytes,
            new DocumentToMarkdownOptions { IncludeYamlFrontMatter = false });

        // Assert
        int l1 = result.Markdown.IndexOf("LeftColLine1", StringComparison.Ordinal);
        int l2 = result.Markdown.IndexOf("LeftColLine2", StringComparison.Ordinal);
        int l3 = result.Markdown.IndexOf("LeftColLine3", StringComparison.Ordinal);
        int r1 = result.Markdown.IndexOf("RightColLine1", StringComparison.Ordinal);
        int r2 = result.Markdown.IndexOf("RightColLine2", StringComparison.Ordinal);
        int r3 = result.Markdown.IndexOf("RightColLine3", StringComparison.Ordinal);
        Assert.IsTrue(l1 >= 0 && l2 > l1 && l3 > l2, $"左欄順序錯誤：\n{result.Markdown}");
        Assert.IsTrue(r1 > l3 && r2 > r1 && r3 > r2, $"右欄應接在完整左欄之後，實際輸出：\n{result.Markdown}");
    }

    /// <summary>測試 PDF 頁面含 2x2 鄰接矩形但僅單列具文字（不足構成兩列表格而被拒）時，其內文字不得遭 consumedRuns 提前吞沒而靜默遺失。</summary>
    [TestMethod]
    public void Given_PdfGridRejectedDueToSinglePopulatedRow_When_ConvertToMarkdown_Then_PreservesTextAsFreeContent()
    {
        // Arrange
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .AddPage(PdfPageSize.A4Portrait, page =>
            {
                page.AddPositionedBox(40, 60, 120, 30, "F3F4F6", "111827", 1.0, 0.0);
                page.AddPositionedBox(160, 60, 120, 30, "F3F4F6", "111827", 1.0, 0.0);
                page.AddPositionedBox(40, 90, 120, 30, "FFFFFF", "111827", 1.0, 0.0);
                page.AddPositionedBox(160, 90, 120, 30, "FFFFFF", "111827", 1.0, 0.0);
                page.AddPositionedText(46, 66, 108, 18, "BannerLeft", 11, false, "000000");
                page.AddPositionedText(166, 66, 108, 18, "BannerRight", 11, false, "000000");
            })
            .ToBytes();

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(
            pdfBytes,
            new DocumentToMarkdownOptions { IncludeYamlFrontMatter = false });

        // Assert
        StringAssert.Contains(result.Markdown, "BannerLeft");
        StringAssert.Contains(result.Markdown, "BannerRight");
    }

    /// <summary>測試 Word 清單後緊接一般段落轉為 Markdown 時，應插入空行隔開以免重解析時遭清單延續行吸收。</summary>
    [TestMethod]
    public void Given_WordBulletListFollowedByParagraph_When_ConvertToMarkdown_Then_SeparatesListAndParagraphWithBlankLine()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddBulletList(["FirstItem"])
            .AddParagraph("AfterParagraph")
            .ToBytes();

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(
            docx,
            new DocumentToMarkdownOptions { IncludeYamlFrontMatter = false });
        MarkdownDocument reparsed = MorionMarkdown.Parse(result.Markdown);

        // Assert
        Assert.AreEqual(2, reparsed.Blocks.Count, $"清單與段落應為兩個獨立區塊，實際 Markdown：\n{result.Markdown}");
        Assert.IsInstanceOfType<MarkdownListBlock>(reparsed.Blocks[0]);
        Assert.IsInstanceOfType<MarkdownParagraphBlock>(reparsed.Blocks[1]);
    }

    /// <summary>測試 Word 段落帶有 numId="0"（ECMA-376 停用清單編號）時，轉為 Markdown 應維持一般段落而非清單項目（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_WordParagraphWithZeroNumId_When_ConvertToMarkdown_Then_EmitsPlainParagraphNotListItem()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .AddParagraph("NotAListItem")
            .ToBytes();
        byte[] patchedDocx = InjectZeroNumIdIntoFirstParagraph(baseDocx);

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(
            patchedDocx,
            new DocumentToMarkdownOptions { IncludeYamlFrontMatter = false });

        // Assert
        Assert.IsFalse(result.Markdown.TrimStart().StartsWith("- ", StringComparison.Ordinal),
            $"numId=0 不得轉成項目符號清單，實際輸出：{result.Markdown}");
        StringAssert.Contains(result.Markdown, "NotAListItem");
    }

    /// <summary>測試 Flat OPC Word 文件內文提及 xl/workbook.xml 或 ppt/presentation.xml 時，來源偵測應依據 pkg:part 名稱判定為 Word 而非誤判為 Excel／PowerPoint。</summary>
    [TestMethod]
    public void Given_FlatOpcWordMentioningWorkbookAndPresentationPaths_When_ConvertToMarkdown_Then_DetectsAsWordAndExtractsBody()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddParagraph("Refer to xl/workbook.xml and ppt/presentation.xml for details.")
            .ToBytes();
        byte[] flatOpcBytes = Encoding.UTF8.GetBytes(FlatOpcXmlConverter.ToFlatOpcXml(docx));

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(
            flatOpcBytes,
            new DocumentToMarkdownOptions { IncludeYamlFrontMatter = false });

        // Assert
        Assert.AreEqual(MarkdownSourceDocumentKind.Word, result.SourceKind);
        StringAssert.Contains(result.Markdown, "Refer to xl/workbook.xml and ppt/presentation.xml for details.");
    }

    /// <summary>測試匯出圖片且 AssetsDirectoryName 包含空白或括號時，產出的圖片連結應以角括號包裹並可由 CommonMark 正確重解析為 MarkdownImageInline。</summary>
    [TestMethod]
    public void Given_AssetsDirectoryNameWithSpaces_When_ConvertWordWithImageToMarkdown_Then_EmitsValidAngleBracketImageLink()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .AddImage(MinimalPngBytes, img => img.WidthInches(1.0).AltText("Logo"))
            .ToBytes();
        var options = new DocumentToMarkdownOptions
        {
            IncludeYamlFrontMatter = false,
            ImageMode = MarkdownExportImageMode.ExternalFileReference,
            AssetsDirectoryName = "my assets (v2)"
        };

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(docx, options);
        MarkdownDocument reparsed = MorionMarkdown.Parse(result.Markdown);

        // Assert
        StringAssert.Contains(result.Markdown, "![Logo](<my assets (v2)/img_01.png>)");
        var para = (MarkdownParagraphBlock)reparsed.Blocks[0];
        Assert.IsTrue(para.Inlines.OfType<MarkdownImageInline>().Any(),
            $"輸出圖片語法必須可被 CommonMark 解析為圖片行內節點，實際：{result.Markdown}");
    }

    /// <summary>測試 Markdown 表格內含類等號散文（=100 USD、=-5 ms、=(approx)）或帶 _xll./_xlws. 前綴之危險外部函式與 REGISTER 時，轉換為 Excel 應一律視為純文字而非公式（反面安全測試）。</summary>
    [TestMethod]
    public void Given_MarkdownTableWithProseEqualsAndPrefixedDangerousFunctions_When_ConvertToWorkbook_Then_StoresAsPlainTextNotFormulas()
    {
        // Arrange
        const string markdown = """
            | Key | Value |
            | --- | --- |
            | Delta | =100 USD |
            | Latency | =-5 ms |
            | Note | =(approx) |
            | XllExec | =_xll.EXEC("calc") |
            | XlwsWeb | =_xlws.WEBSERVICE("https://evil.test") |
            | XlmReg | =REGISTER("kernel32","WinExec","JCJ") |
            | SafeMath | =(1+2)*3 |
            | SafeSum | =SUM(B2:B2)+1 |
            """;

        // Act
        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(markdown);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData ws = wb.Sheets[0];

        // Assert
        Assert.IsNull(ws.GetCell(2, 2)?.Formula, "=100 USD 應為純文字");
        Assert.IsNull(ws.GetCell(3, 2)?.Formula, "=-5 ms 應為純文字");
        Assert.IsNull(ws.GetCell(4, 2)?.Formula, "=(approx) 應為純文字");
        Assert.IsNull(ws.GetCell(5, 2)?.Formula, "=_xll.EXEC 應被阻擋為純文字");
        Assert.IsNull(ws.GetCell(6, 2)?.Formula, "=_xlws.WEBSERVICE 應被阻擋為純文字");
        Assert.IsNull(ws.GetCell(7, 2)?.Formula, "=REGISTER 應被阻擋為純文字");
        Assert.AreEqual("(1+2)*3", ws.GetCell(8, 2)?.Formula, "合法括號算式 =(1+2)*3 應保留為公式");
        Assert.AreEqual("SUM(B2:B2)+1", ws.GetCell(9, 2)?.Formula, "合法函式算式 =SUM(B2:B2)+1 應保留為公式");
    }

    /// <summary>測試單引號工作表名稱含雙引號（'S"1'）夾帶危險外部函式（WEBSERVICE/EXEC/REGISTER）時，轉換為 Excel 不得遭繞過而一律降級為純文字（反面安全繞過回歸測試）。</summary>
    [TestMethod]
    public void Given_SingleQuotedSheetWithDoubleQuoteWrappingDangerousFormula_When_ConvertToWorkbook_Then_BlocksFormulaAndStoresPlainText()
    {
        // Arrange
        const string markdown = """
            | Case | Cell |
            | --- | --- |
            | DirectWeb | ='S"1'!A1+WEBSERVICE(A1)+'S"2'!A1 |
            | ParenWeb | =('S"1'!A1+WEBSERVICE(A1)+'S"2'!A1) |
            | ExecBypass | ='S"1'!A1+EXEC("calc.exe")+'S"2'!A1 |
            | EscapedQuoteBypass | ='S''1"2'!A1+_xlfn.WEBSERVICE(A1)+'S"3'!A1 |
            """;

        // Act
        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(markdown);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData ws = wb.Sheets[0];

        // Assert
        Assert.IsNull(ws.GetCell(2, 2)?.Formula, "含雙引號工作表名稱夾帶 WEBSERVICE 應被阻擋");
        Assert.IsNull(ws.GetCell(3, 2)?.Formula, "括號包裹之單引號工作表名稱夾帶 WEBSERVICE 應被阻擋");
        Assert.IsNull(ws.GetCell(4, 2)?.Formula, "含雙引號工作表名稱夾帶 EXEC 應被阻擋");
        Assert.IsNull(ws.GetCell(5, 2)?.Formula, "含跳脫單引號與雙引號之工作表名稱夾帶 _xlfn.WEBSERVICE 應被阻擋");
    }

    /// <summary>測試開頭形似儲存格、函式或工作表參照但後方夾帶散文文字（=Q1 revenue、=O(n) complexity、=SUM(A1:A5) USD、=Sheet1!A1 notes）時，應儲存為純文字而非無效公式（反面邊界測試）。</summary>
    [TestMethod]
    public void Given_EqualsProseAfterCellFunctionOrSheetPrefix_When_ConvertToWorkbook_Then_StoresAsPlainTextNotFormulas()
    {
        // Arrange
        const string markdown = """
            | Case | Cell |
            | --- | --- |
            | CellProse | =Q1 revenue |
            | BigOProse | =O(n) complexity |
            | FuncUnit | =SUM(A1:A5) USD |
            | SheetProse | =Sheet1!A1 notes |
            | TopLevelComma | =A1, B2 |
            """;

        // Act
        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(markdown);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData ws = wb.Sheets[0];

        // Assert
        Assert.IsNull(ws.GetCell(2, 2)?.Formula, "=Q1 revenue 應為純文字");
        Assert.IsNull(ws.GetCell(3, 2)?.Formula, "=O(n) complexity 應為純文字");
        Assert.IsNull(ws.GetCell(4, 2)?.Formula, "=SUM(A1:A5) USD 應為純文字");
        Assert.IsNull(ws.GetCell(5, 2)?.Formula, "=Sheet1!A1 notes 應為純文字");
        Assert.IsNull(ws.GetCell(6, 2)?.Formula, "=A1, B2 頂層逗號應為純文字");
    }

    /// <summary>測試合法跨工作表單引號參照（含空白、括號與雙引號但無危險函式）與標準函式運算式轉換為 Excel 時，應完整保留為公式（正面對照測試）。</summary>
    [TestMethod]
    public void Given_SafeSingleQuotedSheetAndStandardExcelFormulas_When_ConvertToWorkbook_Then_PreservesFormulas()
    {
        // Arrange
        const string markdown = """
            | Case | Cell |
            | --- | --- |
            | QuotedSheetParen | ='Sales (2026)'!A1+10 |
            | QuotedSheetQuote | ='S"1'!A1+'S"2'!B2 |
            | SheetRange | =SUM(Sheet1!A1:A5)*2 |
            | IfFormula | =IF(A2>0, "OK", "Zero") |
            """;

        // Act
        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(markdown);
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData ws = wb.Sheets[0];

        // Assert
        Assert.AreEqual("'Sales (2026)'!A1+10", ws.GetCell(2, 2)?.Formula);
        Assert.AreEqual("'S\"1'!A1+'S\"2'!B2", ws.GetCell(3, 2)?.Formula);
        Assert.AreEqual("SUM(Sheet1!A1:A5)*2", ws.GetCell(4, 2)?.Formula);
        Assert.AreEqual("IF(A2>0, \"OK\", \"Zero\")", ws.GetCell(5, 2)?.Formula);
    }

    private static byte[] InjectZeroNumIdIntoFirstParagraph(byte[] docxBytes)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        using var input = new MemoryStream(docxBytes);
        using var output = new MemoryStream();
        using (var inZip = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: true))
        using (var outZip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry entry in inZip.Entries)
            {
                ZipArchiveEntry dest = outZip.CreateEntry(entry.FullName);
                using Stream srcStream = entry.Open();
                using Stream dstStream = dest.Open();
                if (string.Equals(entry.FullName, "word/document.xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument doc = XDocument.Load(srcStream);
                    XElement p = doc.Root!.Element(w + "body")!.Element(w + "p")!;
                    XElement pPr = p.Element(w + "pPr") ?? new XElement(w + "pPr");
                    if (pPr.Parent is null) p.AddFirst(pPr);
                    pPr.Add(new XElement(w + "numPr",
                        new XElement(w + "ilvl", new XAttribute(w + "val", "0")),
                        new XElement(w + "numId", new XAttribute(w + "val", "0"))));
                    doc.Save(dstStream);
                }
                else
                {
                    srcStream.CopyTo(dstStream);
                }
            }
        }

        return output.ToArray();
    }
}
