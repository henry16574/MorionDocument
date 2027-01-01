using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Markdown</c> 之 <see cref="MorionMarkdownDocument"/> 多格式檔案輸出（PDF/Word/PPTX/XLSX/HTML/Markdown/C#）與 <see cref="MarkdownFormattingHelper"/> 正反面測試。
/// </summary>
[TestClass]
public sealed class MarkdownBridgeSaveAndHelperTests
{
    /// <summary>
    /// 測試 <see cref="MorionMarkdownDocument"/> 將 Markdown 檔案同步與非同步儲存為 PDF、Word、Presentation、Workbook、HTML、反向 Markdown 與 C# 程式碼（正面測試）
    /// </summary>
    [TestMethod]
    public async Task Given_MarkdownFileWithHeadingTableAndMermaid_When_SavedAcrossAllTargetFormats_Then_WritesValidOutputFiles()
    {
        // Arrange
        string tempDir = Path.Combine(Path.GetTempPath(), $"morion-md-cov-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string mdPath = Path.Combine(tempDir, "input.md");
        string pdfPath = Path.Combine(tempDir, "out.pdf");
        string docxPath = Path.Combine(tempDir, "out.docx");
        string pptxSync = Path.Combine(tempDir, "out-sync.pptx");
        string pptxAsync = Path.Combine(tempDir, "out-async.pptx");
        string xlsxSync = Path.Combine(tempDir, "out-sync.xlsx");
        string xlsxAsync = Path.Combine(tempDir, "out-async.xlsx");
        string htmlPath = Path.Combine(tempDir, "out.html");
        string roundTripMd = Path.Combine(tempDir, "roundtrip.md");

        const string markdown = """
            # Architecture Overview

            | Metric | Target |
            | :--- | :--- |
            | Alloc | 0 B |

            ```mermaid
            flowchart LR
                A[Markdown] --> B[Office]
            ```
            """;
        File.WriteAllText(mdPath, markdown);

        try
        {
            // Act
            MorionMarkdownDocument.SaveMarkdownAsPdf(mdPath, pdfPath);
            MorionMarkdownDocument.SaveMarkdownAsWord(mdPath, docxPath);
            MorionMarkdownDocument.SaveMarkdownAsPresentation(mdPath, pptxSync);
            await MorionMarkdownDocument.SaveMarkdownAsPresentationAsync(mdPath, pptxAsync);
            MorionMarkdownDocument.SaveMarkdownAsWorkbook(mdPath, xlsxSync);
            await MorionMarkdownDocument.SaveMarkdownAsWorkbookAsync(mdPath, xlsxAsync);
            MorionMarkdownDocument.SaveMarkdownAsHtml(mdPath, htmlPath);
            DocumentToMarkdownResult backRes = MorionMarkdownDocument.SaveAsMarkdown(docxPath, roundTripMd);
            var csRes = await MorionMarkdownDocument.ConvertMarkdownToCSharpAsync(markdown);

            // Assert
            Assert.IsTrue(File.Exists(pdfPath) && new FileInfo(pdfPath).Length > 200);
            Assert.IsTrue(File.Exists(docxPath) && new FileInfo(docxPath).Length > 500);
            Assert.IsTrue(File.Exists(pptxSync) && new FileInfo(pptxSync).Length > 500);
            Assert.IsTrue(File.Exists(pptxAsync) && new FileInfo(pptxAsync).Length > 500);
            Assert.IsTrue(File.Exists(xlsxSync) && new FileInfo(xlsxSync).Length > 500);
            Assert.IsTrue(File.Exists(xlsxAsync) && new FileInfo(xlsxAsync).Length > 500);
            StringAssert.Contains(File.ReadAllText(htmlPath), "<svg");
            StringAssert.Contains(backRes.Markdown, "Architecture Overview");
            Assert.IsTrue(csRes.Code.Length > 50);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// 測試 <see cref="MarkdownFormattingHelper.InsertSnippetAt"/> 於有效游標位置插入片段並回傳新游標位移（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_ValidCaretOffset_When_InsertSnippetAtCalled_Then_InsertsSnippetAndAdvancesCaret()
    {
        // Arrange
        const string source = "Hello World";

        // Act
        (string updated, int newCaret) = MarkdownFormattingHelper.InsertSnippetAt(source, caretOffset: 5, snippet: "| Col |");

        // Assert
        Assert.AreEqual("Hello\n\n| Col |\n World", updated);
        Assert.AreEqual(15, newCaret);
    }

    /// <summary>
    /// 測試 <see cref="MarkdownFormattingHelper.InsertSnippetAt"/> 傳入負數或超出長度的游標索引與 <see cref="MorionMarkdownDocument.SaveAsMarkdown"/> 傳入巨集檔案時之邊界與拒絕行為（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_OutOfRangeCaretOrMacroFile_When_InsertSnippetAtOrSaveAsMarkdown_Then_ClampsCaretSafelyAndRejectsMacroFormat()
    {
        // Arrange
        string macroPath = Path.Combine(Path.GetTempPath(), $"unsafe-{Guid.NewGuid():N}.xlsm");
        string outMd = Path.Combine(Path.GetTempPath(), $"out-{Guid.NewGuid():N}.md");

        // Act
        (string clampedStart, int startCaret) = MarkdownFormattingHelper.InsertSnippetAt("ABC", caretOffset: -10, snippet: "X");
        (string clampedEnd, int endCaret) = MarkdownFormattingHelper.InsertSnippetAt("ABC", caretOffset: 999, snippet: "Z");

        // Assert
        Assert.AreEqual("X\nABC", clampedStart);
        Assert.AreEqual(2, startCaret);
        Assert.AreEqual("ABC\n\nZ\n", clampedEnd);
        Assert.AreEqual(7, endCaret);
        Assert.ThrowsException<NotSupportedException>(() => MorionMarkdownDocument.SaveAsMarkdown(macroPath, outMd));
    }
}
