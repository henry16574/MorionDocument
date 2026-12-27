using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Pdf.Rendering;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 驗證 Plan A/B Markdown 雙向橋接修正：圖片路徑穿越封鎖（相對上層、絕對路徑、UNC）、
/// Mermaid 跨格式轉換、簡報區塊原始順序保留、PDF 公式去重與活頁簿首列空白位移及巨集拒絕。
/// </summary>
[TestClass]
public sealed class MarkdownBridgeRegressionTests
{
    private static readonly XNamespace P = "http://schemas.openxmlformats.org/presentationml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";

    /// <summary>驗證 Markdown 圖片含上層路徑穿越（../secret.png）時，轉 Word 不得嵌入 BaseDirectory 以外的本機檔案。</summary>
    [TestMethod]
    public void Given_MarkdownWithParentTraversalImageUrl_When_ConvertedToWord_Then_DoesNotEmbedOutsideFile()
    {
        // Arrange
        string rootDir = Path.Combine(Path.GetTempPath(), $"morion-md-trav-{Guid.NewGuid():N}");
        string subDir = Path.Combine(rootDir, "docs");
        Directory.CreateDirectory(subDir);
        File.WriteAllBytes(Path.Combine(rootDir, "secret.png"), CreateTinyPngBytes());
        const string md = "# Security\n\n![secret](../secret.png)\n";
        var opts = new MarkdownToWordOptions { BaseDirectory = subDir };

        try
        {
            // Act
            byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord(md, opts);

            // Assert
            Dictionary<string, byte[]> parts = ReadZipEntries(docx);
            Assert.IsFalse(parts.Keys.Any(k => k.StartsWith("word/media/", StringComparison.OrdinalIgnoreCase)));
        }
        finally
        {
            if (Directory.Exists(rootDir))
            {
                Directory.Delete(rootDir, recursive: true);
            }
        }
    }

    /// <summary>驗證 Markdown 圖片使用絕對檔案路徑時，轉 PDF 不得任意讀取嵌入主機本機圖檔。</summary>
    [TestMethod]
    public void Given_MarkdownWithAbsolutePathImageUrl_When_ConvertedToPdf_Then_DoesNotEmbedArbitraryHostFile()
    {
        // Arrange
        string rootDir = Path.Combine(Path.GetTempPath(), $"morion-md-abs-{Guid.NewGuid():N}");
        string workDir = Path.Combine(rootDir, "work");
        Directory.CreateDirectory(workDir);
        string outsidePng = Path.Combine(rootDir, "outside.png");
        File.WriteAllBytes(outsidePng, CreateTinyPngBytes());
        string md = $"# Absolute Path\n\n![outside]({outsidePng.Replace('\\', '/')})\n";
        var opts = new MarkdownToPdfOptions { BaseDirectory = workDir };

        try
        {
            // Act
            byte[] pdf = MorionMarkdownDocument.ConvertMarkdownToPdf(md, opts);

            // Assert
            IReadOnlyList<PdfPageRenderScene> scenes = MorionDocument.ExtractPdfPageRenderScenes(pdf);
            Assert.AreEqual(1, scenes.Count);
            Assert.AreEqual(0, scenes[0].Images.Count);
        }
        finally
        {
            if (Directory.Exists(rootDir))
            {
                Directory.Delete(rootDir, recursive: true);
            }
        }
    }

    /// <summary>驗證 Markdown 圖片使用 UNC 網路共享路徑時，轉簡報應安全略過且不嵌入媒體。</summary>
    [TestMethod]
    public void Given_MarkdownWithUncPathImageUrl_When_ConvertedToPresentation_Then_SkipsUncWithoutMedia()
    {
        // Arrange
        const string md = "# UNC Guard\n\n![unc](\\\\nonexistent-host\\share\\secret.png)\n";

        // Act
        byte[] pptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(md);

        // Assert
        Dictionary<string, byte[]> parts = ReadZipEntries(pptx);
        Assert.IsFalse(parts.Keys.Any(k => k.StartsWith("ppt/media/", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>驗證僅含 Mermaid 圖表而無表格的 Markdown 轉活頁簿時，摘要表應完整保留 MermaidDiagram 紀錄。</summary>
    [TestMethod]
    public void Given_MarkdownWithMermaidDiagram_When_ConvertedToWorkbook_Then_RecordsMermaidDiagramInSummarySheet()
    {
        // Arrange
        const string md = """
            # Architecture

            ```mermaid
            flowchart LR
                Client --> Server
            ```
            """;

        // Act
        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(md);

        // Assert
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        Assert.IsTrue(wb.Sheets.Any(s => string.Equals(s.Name, "Document", StringComparison.OrdinalIgnoreCase)));
        WorksheetReadData docSheet = wb.Sheets.First(s => string.Equals(s.Name, "Document", StringComparison.OrdinalIgnoreCase));
        List<string> allValues = docSheet.Rows.SelectMany(r => r.Cells).Select(c => c.RawValue ?? string.Empty).ToList();
        CollectionAssert.Contains(allValues, "MermaidDiagram");
    }

    /// <summary>驗證 Markdown 含交錯段落、程式碼與清單轉簡報時，投影片形狀依原始文件順序由上而下排列。</summary>
    [TestMethod]
    public void Given_InterleavedMarkdownBlocks_When_ConvertedToPresentation_Then_PreservesTopToBottomDocumentOrder()
    {
        // Arrange
        const string md = """
            # Ordered Slide

            IntroFirstToken

            ```csharp
            CodeSecondToken();
            ```

            - BulletThirdToken
            """;

        // Act
        byte[] pptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(md);

        // Assert
        Dictionary<string, byte[]> parts = ReadZipEntries(pptx);
        XDocument slideXml = XDocument.Parse(Encoding.UTF8.GetString(parts["ppt/slides/slide1.xml"]));
        long yIntro = FindShapeTopEmu(slideXml, "IntroFirstToken");
        long yCode = FindShapeTopEmu(slideXml, "CodeSecondToken");
        long yBullet = FindShapeTopEmu(slideXml, "BulletThirdToken");
        Assert.IsTrue(yIntro > 0L);
        Assert.IsTrue(yCode > yIntro, "Code block must appear below the preceding intro paragraph.");
        Assert.IsTrue(yBullet > yCode, "Bullet list must appear below the preceding code block.");
    }

    /// <summary>驗證含公式註記之 PDF 反向轉 Markdown 時，公式區塊僅輸出一次且不與重疊字形重複。</summary>
    [TestMethod]
    public void Given_PdfWithEquationAnnotation_When_ConvertedToMarkdown_Then_EmitsEquationOnceWithoutDuplication()
    {
        // Arrange
        byte[] basePdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Trailing note paragraph.")
            .ToBytes();
        byte[] pdfWithEq = MorionDocument.ApplyPdfEquations(
            basePdf,
            [new Morion.Document.Equations.PdfEquationAnnotation(
                PageNumber: 1,
                NormalizedLeft: 0.10,
                NormalizedTop: 0.25,
                NormalizedWidth: 0.45,
                NormalizedHeight: 0.08,
                Latex: "E = mc^2")]);

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(pdfWithEq);

        // Assert
        StringAssert.Contains(result.Markdown, "E = mc^2");
        int occurrences = CountOccurrences(result.Markdown, "E = mc^2");
        Assert.AreEqual(1, occurrences, "Equation annotation should be emitted exactly once without raw glyph duplication.");
        StringAssert.Contains(result.Markdown, "Trailing note paragraph.");
    }

    /// <summary>驗證 Excel 工作表第 1 列為空白、資料從第 2 列起始時，反向轉 Markdown 應以首個非空白列為表頭。</summary>
    [TestMethod]
    public void Given_WorkbookWithBlankFirstRow_When_ConvertedToMarkdown_Then_UsesFirstPopulatedRowAsHeader()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Sales", ws =>
            {
                ws.Cell("B2", c => c.Text("Item"));
                ws.Cell("C2", c => c.Text("Qty"));
                ws.Cell("B3", c => c.Text("Widget"));
                ws.Cell("C3", c => c.Integer(42));
            })
            .ToBytes();

        // Act
        DocumentToMarkdownResult result = MorionMarkdownDocument.ConvertToMarkdown(xlsx);

        // Assert
        StringAssert.Contains(result.Markdown, "| Item | Qty |");
        StringAssert.Contains(result.Markdown, "| --- | --- |");
        StringAssert.Contains(result.Markdown, "| Widget | 42 |");
    }

    /// <summary>驗證含 vbaProject.bin 巨集負載的活頁簿位元組轉 Markdown 時應拋出 NotSupportedException。</summary>
    [TestMethod]
    public void Given_WorkbookBytesContainingVbaProject_When_ConvertedToMarkdown_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] cleanXlsx = MorionDocument.CreateWorkbook()
            .AddSheet("Data", ws => ws.Cell("A1", c => c.Text("Safe")))
            .ToBytes();
        byte[] macroXlsx = InjectZipEntry(cleanXlsx, "xl/vbaProject.bin", [0xD0, 0xCF, 0x11, 0xE0]);

        // Act
        Action act = () => MorionMarkdownDocument.ConvertToMarkdown(macroXlsx);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>驗證以巨集副檔名（.xlsm）呼叫檔案路徑版 ConvertToMarkdown 時應直接拒絕並拋出 NotSupportedException。</summary>
    [TestMethod]
    public void Given_MacroEnabledFilePath_When_ConvertToMarkdownCalled_Then_ThrowsNotSupportedException()
    {
        // Arrange
        const string macroPath = "malicious-report.xlsm";

        // Act
        Action act = () => MorionMarkdownDocument.ConvertToMarkdown(macroPath);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    private static long FindShapeTopEmu(XDocument slideXml, string needle)
    {
        foreach (XElement sp in slideXml.Descendants(P + "sp"))
        {
            string text = string.Concat(sp.Descendants(A + "t").Select(t => t.Value));
            if (text.Contains(needle, StringComparison.Ordinal))
            {
                XElement? off = sp.Descendants(A + "off").FirstOrDefault();
                if (off is not null &&
                    long.TryParse((string?)off.Attribute("y"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long y))
                {
                    return y;
                }
            }
        }

        return -1;
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0;
        int pos = 0;
        while ((pos = text.IndexOf(value, pos, StringComparison.Ordinal)) >= 0)
        {
            count++;
            pos += value.Length;
        }

        return count;
    }

    private static byte[] InjectZipEntry(byte[] zipBytes, string entryPath, byte[] entryPayload)
    {
        using var outMs = new MemoryStream();
        using (var inMs = new MemoryStream(zipBytes))
        using (var inZip = new ZipArchive(inMs, ZipArchiveMode.Read))
        using (var outZip = new ZipArchive(outMs, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (ZipArchiveEntry src in inZip.Entries)
            {
                ZipArchiveEntry dst = outZip.CreateEntry(src.FullName);
                using Stream s = src.Open();
                using Stream d = dst.Open();
                s.CopyTo(d);
            }

            ZipArchiveEntry injected = outZip.CreateEntry(entryPath);
            using Stream injStream = injected.Open();
            injStream.Write(entryPayload, 0, entryPayload.Length);
        }

        return outMs.ToArray();
    }

    private static Dictionary<string, byte[]> ReadZipEntries(byte[] zipBytes)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        using var ms = new MemoryStream(zipBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            using Stream s = entry.Open();
            using var copy = new MemoryStream();
            s.CopyTo(copy);
            map[entry.FullName.Replace('\\', '/')] = copy.ToArray();
        }

        return map;
    }

    private static byte[] CreateTinyPngBytes()
    {
        return Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO7Z0sQAAAAASUVORK5CYII=");
    }
}
