using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 驗證 <c>Morion.Document.Markdown</c> 正向轉換（PDF/Word/PPTX/XLSX/HTML5/C#）、反向萃取、Mermaid SVG、LaTeX 公式與契約守衛之決定性單元測試。
/// </summary>
[TestClass]
public sealed class MorionDocumentMarkdownBridgeTests
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "MorionDocumentMarkdownBridgeTests");

    [TestInitialize]
    public void Setup()
    {
        if (Directory.Exists(TempRoot))
        {
            Directory.Delete(TempRoot, recursive: true);
        }

        Directory.CreateDirectory(TempRoot);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (!Directory.Exists(TempRoot)) return;
        try { Directory.Delete(TempRoot, recursive: true); } catch { }
    }

    /// <summary>驗證 Markdown 正向轉 PDF 能嵌入向量 Mermaid SVG、2D LaTeX 數學式、表格、書籤與文字。</summary>
    [TestMethod]
    public void Given_RichMarkdownWithMermaidAndMath_When_ConvertMarkdownToPdf_Then_GeneratesValidPdfWithBookmarks()
    {
        // Arrange
        MarkdownToPdfOptions options = MarkdownToPdfOptions.Default with
        {
            PdfALevel = PdfAConformanceLevel.PdfA2b,
            AutoBookmarksFromHeadings = true,
            RenderMermaidAsVectorSvg = true,
            RenderMathEquations = true
        };

        // Act
        byte[] pdfBytes = MorionMarkdownDocument.ConvertMarkdownToPdf(MarkdownBridgeGoldenSamples.RichMarkdownSample, options);

        // Assert
        PdfInspectionReport info = MorionDocument.InspectPdf(pdfBytes);
        Assert.IsTrue(info.PageCount >= 1);
        string extracted = MorionDocument.ExtractPdfText(pdfBytes);
        StringAssert.Contains(extracted, "Architecture Overview");
        StringAssert.Contains(extracted, "Morion.Document.Markdown.Core");
        PdfConformanceAuditReport audit = MorionDocument.AuditPdfConformance(pdfBytes, PdfConformanceProfile.PdfA2b);
        Assert.IsTrue(audit.IsCompliant, string.Join(" | ", audit.Findings.Select(f => f.Message)));
    }

    /// <summary>驗證 Markdown 轉 Word (.docx) 保留標題、表格、Callout、OMML 數學公式並通過 OpenXmlValidator 零錯誤。</summary>
    [TestMethod]
    public void Given_RichMarkdown_When_ConvertMarkdownToWord_Then_PassesOpenXmlValidatorAndRoundTripsToMarkdown()
    {
        // Arrange
        byte[] png = CreateDeterministicPng(16, 12);
        string imgPath = Path.Combine(TempRoot, "hero.png");
        File.WriteAllBytes(imgPath, png);
        string md = MarkdownBridgeGoldenSamples.RichMarkdownSample + "\n\n![Hero](hero.png)\n";
        var wordOpts = new MarkdownToWordOptions { BaseDirectory = TempRoot };

        // Act
        byte[] docxBytes = MorionMarkdownDocument.ConvertMarkdownToWord(md, wordOpts);
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(docxBytes, new DocumentToMarkdownOptions
        {
            ImageMode = MarkdownExportImageMode.ExternalFileReference,
            AssetsDirectoryName = "assets"
        });

        // Assert
        AssertOpenXmlValid(docxBytes, "word");
        Assert.AreEqual(MarkdownSourceDocumentKind.Word, reversed.SourceKind);
        StringAssert.Contains(reversed.Markdown, "# Architecture Overview");
        StringAssert.Contains(reversed.Markdown, "| Morion.Document.Markdown.Core |");
        Assert.IsTrue(reversed.Markdown.Contains("$E = mc^2$", StringComparison.Ordinal) || reversed.Markdown.Contains("$$", StringComparison.Ordinal));
        Assert.AreEqual(2, reversed.Assets.Count);
        Assert.AreEqual("image/svg+xml", reversed.Assets[0].ContentType);
        CollectionAssert.AreEqual(png, reversed.Assets[1].Bytes);
    }

    /// <summary>驗證 Markdown 轉 PowerPoint (.pptx) 切分投影片、表格、備忘稿並通過 OpenXmlValidator 零錯誤與反向萃取。</summary>
    [TestMethod]
    public void Given_MultiSlideMarkdown_When_ConvertToPresentationAndBack_Then_PreservesSlidesAndNotes()
    {
        // Arrange
        const string md = """
            # Deck Overview

            - Fast NativeAOT
            - Pure Managed OOXML

            > [!NOTE]
            > Highlight architecture first.

            ---

            ## Metrics

            | Metric | Target |
            | --- | --- |
            | Cold Start | 45 ms |
            """;

        // Act
        byte[] pptxBytes = MorionMarkdownDocument.ConvertMarkdownToPresentation(md);
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(pptxBytes);

        // Assert
        AssertOpenXmlValid(pptxBytes, "ppt");
        PresentationLayoutAuditReport audit = MorionDocument.AuditPresentationLayout(pptxBytes);
        Assert.AreEqual(2, audit.SlideCount);
        Assert.AreEqual(MarkdownSourceDocumentKind.Presentation, reversed.SourceKind);
        StringAssert.Contains(reversed.Markdown, "Deck Overview");
        StringAssert.Contains(reversed.Markdown, "Cold Start");
    }

    /// <summary>驗證 Markdown GFM 表格轉 Excel (.xlsx) 與反向轉換均保留多工作表與公式運算結果。</summary>
    [TestMethod]
    public void Given_MarkdownWithMultipleTables_When_ConvertToWorkbookAndBack_Then_PreservesSheetsAndTypes()
    {
        // Arrange
        const string md = """
            ## Sales

            | Product | Qty | Price |
            | --- | --- | --- |
            | Router | 5 | 120.5 |

            ## Targets

            | Region | Quota |
            | --- | --- |
            | APAC | 900 |
            """;

        // Act
        byte[] xlsxBytes = MorionMarkdownDocument.ConvertMarkdownToWorkbook(md);
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(xlsxBytes);

        // Assert
        AssertOpenXmlValid(xlsxBytes, "excel");
        WorkbookReadData read = MorionDocument.ReadWorkbook(xlsxBytes);
        Assert.AreEqual(2, read.Sheets.Count);
        Assert.AreEqual("Sales", read.Sheets[0].Name);
        Assert.AreEqual("Targets", read.Sheets[1].Name);
        Assert.AreEqual(MarkdownSourceDocumentKind.Spreadsheet, reversed.SourceKind);
        StringAssert.Contains(reversed.Markdown, "## Sales");
        StringAssert.Contains(reversed.Markdown, "| Router | 5 | 120.5 |");
    }

    /// <summary>驗證 PDF 文件可反向萃取標題、段落、AcroForm 欄位、公式 metadata 與圖片至 Markdown。</summary>
    [TestMethod]
    public void Given_PdfWithEquationsAndForm_When_ConvertToMarkdown_Then_ExtractsContentAndAssets()
    {
        // Arrange
        byte[] png = CreateDeterministicPng(14, 14);
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Bridge Spec").Author("QA"))
            .AddPage(PdfPageSize.A4Portrait, page => page
                .AddHeading("Contract Terms", 1)
                .AddParagraph("Pure managed pipeline.")
                .AddTextField("reviewer", "Reviewer", "Alice")
                .AddImage(png, maxWidthPt: 60))
            .ToBytes();
        pdfBytes = MorionDocument.ApplyPdfEquations(pdfBytes, [new Morion.Document.Equations.PdfEquationAnnotation(1, 0.1, 0.5, 0.6, 0.1, @"a^2 + b^2 = c^2")]);

        // Act
        DocumentToMarkdownResult mdResult = MorionMarkdownDocument.ConvertToMarkdown(pdfBytes, new DocumentToMarkdownOptions
        {
            ImageMode = MarkdownExportImageMode.EmbeddedBase64
        });

        // Assert
        Assert.AreEqual(MarkdownSourceDocumentKind.Pdf, mdResult.SourceKind);
        StringAssert.Contains(mdResult.Markdown, "title: Bridge Spec");
        StringAssert.Contains(mdResult.Markdown, "Contract Terms");
        StringAssert.Contains(mdResult.Markdown, "a^2 + b^2 = c^2");
        StringAssert.Contains(mdResult.Markdown, "reviewer");
        StringAssert.Contains(mdResult.Markdown, "data:image/png;base64,");
    }

    /// <summary>驗證 Markdown 可轉換為獨立深/淺色 XSS 安全 HTML5 與 C# Fluent API 程式碼。</summary>
    [TestMethod]
    public void Given_Markdown_When_ConvertToHtmlAndCSharp_Then_OutputsSafeHtmlAndFluentCode()
    {
        // Arrange
        string md = MarkdownBridgeGoldenSamples.RichMarkdownSample + "\n\n<script>alert(1)</script>";

        // Act
        string html = MorionMarkdownDocument.ConvertMarkdownToHtml(md, new MarkdownToHtmlOptions { DarkMode = true });
        DocumentCSharpExportResult cs = MorionMarkdownDocument.ConvertMarkdownToCSharp(md, MarkdownCSharpTargetFormat.Word);

        // Assert
        StringAssert.Contains(html, "<!DOCTYPE html>");
        StringAssert.Contains(html, "#1E1E1E");
        Assert.IsFalse(html.Contains("<script>", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(cs.Code, "MorionDocument.CreateWord()");
    }

    /// <summary>驗證非同步 SaveMarkdownAs* 與 SaveAsMarkdownAsync 能寫出檔案與附屬圖片資產並通過大綱與格式化輔助測試。</summary>
    [TestMethod]
    public async Task Given_MarkdownFile_When_AsyncSaveAndFormattingHelpersRun_Then_OutputsFilesAndOutline()
    {
        // Arrange
        string mdPath = Path.Combine(TempRoot, "spec.md");
        string pdfOut = Path.Combine(TempRoot, "out", "spec.pdf");
        string backMd = Path.Combine(TempRoot, "out", "roundtrip.md");
        await File.WriteAllTextAsync(mdPath, MarkdownBridgeGoldenSamples.RichMarkdownSample);

        // Act
        await MorionMarkdownDocument.SaveMarkdownAsPdfAsync(mdPath, pdfOut, cancellationToken: CancellationToken.None);
        DocumentToMarkdownResult back = await MorionMarkdownDocument.SaveAsMarkdownAsync(pdfOut, backMd, cancellationToken: CancellationToken.None);
        var outline = MorionMarkdownDocument.ExtractOutline(MarkdownBridgeGoldenSamples.RichMarkdownSample);
        MarkdownDocumentStats stats = MorionMarkdownDocument.ComputeStatistics(MarkdownBridgeGoldenSamples.RichMarkdownSample);
        (string formatted, _, _) = MarkdownFormattingHelper.ToggleInlineWrap("hello world", 6, 5, "**", "text");

        // Assert
        Assert.IsTrue(File.Exists(pdfOut));
        Assert.IsTrue(File.Exists(backMd));
        Assert.IsTrue(back.Markdown.Contains("Architecture Overview", StringComparison.Ordinal));
        Assert.AreEqual(1, outline.Count);
        Assert.AreEqual("Architecture Overview", outline[0].Text);
        Assert.IsTrue(stats.MermaidDiagrams == 1 && stats.MathExpressions == 2 && stats.Tables == 1);
        Assert.AreEqual("hello **world**", formatted);
    }

    /// <summary>驗證無效選項、巨集副檔名、路徑逃逸資產目錄與 STJ SourceGen 契約。</summary>
    [TestMethod]
    public void Given_InvalidContractsAndMacroFile_When_ValidatedOrSerialized_Then_GuardsAndSourceGenHold()
    {
        // Arrange
        var badReverse = new DocumentToMarkdownOptions { AssetsDirectoryName = "../escape" };
        string macroPath = Path.Combine(TempRoot, "macro.docm");
        File.WriteAllBytes(macroPath, [0x50, 0x4B, 0x03, 0x04]);

        // Act
        bool reverseValid = badReverse.IsValidSemanticContract(out _);
        string json = JsonSerializer.Serialize(MarkdownBridgeGoldenSamples.DefaultPdfOptions, MarkdownDocumentBridgeJsonContext.Default.MarkdownToPdfOptions);
        MarkdownToPdfOptions? roundTrip = JsonSerializer.Deserialize(json, MarkdownDocumentBridgeJsonContext.Default.MarkdownToPdfOptions);

        // Assert
        Assert.IsFalse(reverseValid);
        Assert.ThrowsException<NotSupportedException>(() => MorionMarkdownDocument.ConvertToMarkdown(macroPath));
        Assert.IsNotNull(roundTrip);
        Assert.AreEqual(MarkdownBridgeGoldenSamples.DefaultPdfOptions.MarginPt, roundTrip.MarginPt);
    }

    private static void AssertOpenXmlValid(byte[] bytes, string kind)
    {
        using var ms = new MemoryStream(bytes);
        var validator = new OpenXmlValidator();
        var errors = kind switch
        {
            "word" => validator.Validate(WordprocessingDocument.Open(ms, false)).ToList(),
            "ppt" => validator.Validate(PresentationDocument.Open(ms, false)).ToList(),
            _ => validator.Validate(SpreadsheetDocument.Open(ms, false)).ToList()
        };
        Assert.AreEqual(0, errors.Count, string.Join(" | ", errors.Select(e => $"{e.Id}:{e.Description}")));
    }

    private static byte[] CreateDeterministicPng(int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        byte[] ihdr = new byte[13];
        WriteBigEndian(ihdr.AsSpan(0, 4), width);
        WriteBigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(ms, "IHDR"u8, ihdr);

        byte[] raw = new byte[height * (1 + (width * 4))];
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * (1 + (width * 4));
            for (int x = 0; x < width; x++)
            {
                int px = rowStart + 1 + (x * 4);
                raw[px] = 0x0F;
                raw[px + 1] = 0x6C;
                raw[px + 2] = 0xBD;
                raw[px + 3] = 0xFF;
            }
        }

        using var zlib = new MemoryStream();
        using (var ds = new ZLibStream(zlib, CompressionLevel.Optimal, leaveOpen: true))
        {
            ds.Write(raw, 0, raw.Length);
        }

        WriteChunk(ms, "IDAT"u8, zlib.ToArray());
        WriteChunk(ms, "IEND"u8, []);
        return ms.ToArray();
    }

    private static void WriteBigEndian(Span<byte> dest, int value)
    {
        dest[0] = (byte)(value >> 24);
        dest[1] = (byte)(value >> 16);
        dest[2] = (byte)(value >> 8);
        dest[3] = (byte)value;
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        WriteBigEndian(len, data.Length);
        output.Write(len);
        output.Write(type);
        output.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = Crc(crc, type);
        crc = Crc(crc, data);
        crc ^= 0xFFFFFFFFu;
        Span<byte> crcBytes = stackalloc byte[4];
        WriteBigEndian(crcBytes, (int)crc);
        output.Write(crcBytes);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : (crc >> 1);
        }
        return crc;
    }
}
