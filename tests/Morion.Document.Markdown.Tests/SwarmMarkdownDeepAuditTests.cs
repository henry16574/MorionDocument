using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Graphics;
using Morion.Document.Markdown.Contracts;
using Morion.Document.Markdown.Workspace;
using Morion.Document.Media;
using Morion.Document.Spreadsheet;

namespace Morion.Document.Markdown.Tests;

/// <summary>
/// 針對 <c>Morion.Document.Markdown</c> 正向轉換、反向萃取、安全防護與工作區輔助器深度稽核修正之回歸單元測試套件。
/// </summary>
[TestClass]
public sealed class SwarmMarkdownDeepAuditTests
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "SwarmMarkdownDeepAuditTests");

    /// <summary>初始化預設圖形橋接與乾淨暫存工作目錄。</summary>
    [TestInitialize]
    public void Setup()
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();
        if (Directory.Exists(TempRoot))
        {
            Directory.Delete(TempRoot, recursive: true);
        }

        Directory.CreateDirectory(TempRoot);
    }

    /// <summary>清理每個測試產生之暫存檔案。</summary>
    [TestCleanup]
    public void Cleanup()
    {
        if (!Directory.Exists(TempRoot))
        {
            return;
        }

        try
        {
            Directory.Delete(TempRoot, recursive: true);
        }
        catch
        {
            // Ignore transient file lock release delays.
        }
    }

    #region MarkdownToCSharpConverter 全 Switch 分支獨立測試

    /// <summary>測試 MarkdownToCSharpConverter 在目標格式為 Word 時能正確跳脫雙引號、反斜線、大括號與換行（Switch 分支 1：Word）。</summary>
    [TestMethod]
    public void Given_MarkdownWithQuotesBracesAndBackslashes_When_ConvertMarkdownToCSharpForWord_Then_EmitsBalancedValidWordCode()
    {
        // Arrange
        const string md = "# Quote \"Test\" {Braces}\n\nPath `C:\\Temp\\file.txt` and line1  \nline2.\n";

        // Act
        DocumentCSharpExportResult result = MorionMarkdownDocument.ConvertMarkdownToCSharp(md, MarkdownCSharpTargetFormat.Word);

        // Assert
        StringAssert.Contains(result.Code, "MorionDocument.CreateWord()");
        StringAssert.Contains(result.Code, "C:\\\\Temp\\\\file.txt");
        AssertBalancedDelimitersOutsideStrings(result.Code);
    }

    /// <summary>測試 MarkdownToCSharpConverter 在目標格式為 Pdf 時能輸出語法平衡之 CreatePdf 程式碼（Switch 分支 2：Pdf）。</summary>
    [TestMethod]
    public void Given_MarkdownWithQuotesAndTable_When_ConvertMarkdownToCSharpForPdf_Then_EmitsBalancedValidPdfCode()
    {
        // Arrange
        const string md = "# PDF \"Title\" {1}\n\n| Key | Val |\n| --- | --- |\n| \"A\" | {B} |\n";

        // Act
        DocumentCSharpExportResult result = MorionMarkdownDocument.ConvertMarkdownToCSharp(md, MarkdownCSharpTargetFormat.Pdf);

        // Assert
        StringAssert.Contains(result.Code, "MorionDocument.CreatePdf()");
        AssertBalancedDelimitersOutsideStrings(result.Code);
    }

    /// <summary>測試 MarkdownToCSharpConverter 在目標格式為 Presentation 時能輸出語法平衡之 CreatePresentation 程式碼（Switch 分支 3：Presentation）。</summary>
    [TestMethod]
    public void Given_MultiSlideMarkdownWithQuotes_When_ConvertMarkdownToCSharpForPresentation_Then_EmitsBalancedValidPresentationCode()
    {
        // Arrange
        const string md = "# Slide \"One\" {A}\n\n- Bullet `C:\\ deck`\n\n---\n\n## Slide Two\n\n> [!NOTE]\n> Speaker \"Note\" {B}\n";

        // Act
        DocumentCSharpExportResult result = MorionMarkdownDocument.ConvertMarkdownToCSharp(md, MarkdownCSharpTargetFormat.Presentation);

        // Assert
        StringAssert.Contains(result.Code, "MorionDocument.CreatePresentation()");
        AssertBalancedDelimitersOutsideStrings(result.Code);
    }

    /// <summary>測試 MarkdownToCSharpConverter 在目標格式為 Workbook 時能輸出語法平衡之 CreateWorkbook 程式碼（Switch 分支 4：Workbook）。</summary>
    [TestMethod]
    public void Given_MarkdownTableWithQuotesAndFormulas_When_ConvertMarkdownToCSharpForWorkbook_Then_EmitsBalancedValidWorkbookCode()
    {
        // Arrange
        const string md = "## Revenue \"Q4\"\n\n| Item | Amount |\n| :--- | ---: |\n| \"Core\" {1} | 1200 |\n| Total | =SUM(B2:B2) |\n";

        // Act
        DocumentCSharpExportResult result = MorionMarkdownDocument.ConvertMarkdownToCSharp(md, MarkdownCSharpTargetFormat.Workbook);

        // Assert
        StringAssert.Contains(result.Code, "MorionDocument.CreateWorkbook()");
        AssertBalancedDelimitersOutsideStrings(result.Code);
    }

    /// <summary>測試 MarkdownToCSharpConverter 收到未定義之列舉值時應拋出 ArgumentOutOfRangeException（Switch Default 防禦測試）。</summary>
    [TestMethod]
    public void Given_UndefinedTargetFormat_When_ConvertMarkdownToCSharp_Then_ThrowsArgumentOutOfRangeException()
    {
        // Arrange
        var invalidFormat = (MarkdownCSharpTargetFormat)999;

        // Act
        Action act = () => MorionMarkdownDocument.ConvertMarkdownToCSharp("# Title", invalidFormat);

        // Assert
        Assert.ThrowsException<ArgumentOutOfRangeException>(act);
    }

    #endregion

    #region 安全防禦測試（HTML XSS、路徑穿越、DDE 公式注入、非 Flat OPC XML 與大偏移 Flat OPC）

    /// <summary>測試 MarkdownToHtmlConverter 會阻擋原始 HTML script 標籤與 javascript:/data:text/html 危險連結並正確渲染 Mermaid、警告框與標記（XSS 防禦測試）。</summary>
    [TestMethod]
    public void Given_MarkdownWithXssPayloadsAlertsHighlightAndMermaid_When_ConvertMarkdownToHtml_Then_BlocksScriptsAndRendersRichElements()
    {
        // Arrange
        const string md = """
            # Safe HTML

            <script>alert('xss')</script>

            [ClickJS](javascript:alert(1)) and [ClickData](data:text/html,<script>alert(1)</script>) and [Safe](https://morion.dev).

            ==Highlighted== text[^1].

            > [!TIP]
            > Keep zero allocations.

            ```mermaid
            graph LR
              A[Input] --> B[Output]
            ```

            [^1]: Footnote body.
            """;

        // Act
        string html = MorionMarkdownDocument.ConvertMarkdownToHtml(md);

        // Assert
        Assert.IsFalse(html.Contains("<script>", StringComparison.OrdinalIgnoreCase), "Raw <script> tag must be escaped.");
        Assert.IsFalse(html.Contains("href=\"javascript:", StringComparison.OrdinalIgnoreCase), "javascript: href must be blocked.");
        Assert.IsFalse(html.Contains("href=\"data:text/html", StringComparison.OrdinalIgnoreCase), "data:text/html href must be blocked.");
        StringAssert.Contains(html, "href=\"https://morion.dev\"");
        StringAssert.Contains(html, "<mark>Highlighted</mark>");
        StringAssert.Contains(html, "markdown-alert-tip");
        StringAssert.Contains(html, "<svg");
    }

    /// <summary>測試 DocumentToMarkdownResult.WriteToFile 遇到含相對上層目錄穿越（..）之資產路徑時應拋出 InvalidOperationException（路徑穿越防禦測試）。</summary>
    [TestMethod]
    public void Given_AssetWithParentDirectoryTraversal_When_WriteToFile_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        string targetMd = Path.Combine(TempRoot, "out.md");
        var maliciousAsset = new MarkdownDocumentAsset("../escaped.png", "escaped.png", "image/png", [1, 2, 3]);
        var result = new DocumentToMarkdownResult(
            "# Doc\n",
            MarkdownSourceDocumentKind.Word,
            [maliciousAsset],
            new Dictionary<string, string>(),
            []);

        // Act
        Action act = () => result.WriteToFile(targetMd);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>測試 DocumentToMarkdownResult.WriteToFile 遇到含冒號（NTFS ADS）之資產路徑時應拋出 InvalidOperationException（ADS 路徑防禦測試）。</summary>
    [TestMethod]
    public void Given_AssetWithColonStreamPath_When_WriteToFile_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        string targetMd = Path.Combine(TempRoot, "out.md");
        var maliciousAsset = new MarkdownDocumentAsset("assets/img.png:zone", "img.png", "image/png", [1, 2, 3]);
        var result = new DocumentToMarkdownResult(
            "# Doc\n",
            MarkdownSourceDocumentKind.Word,
            [maliciousAsset],
            new Dictionary<string, string>(),
            []);

        // Act
        Action act = () => result.WriteToFile(targetMd);

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>測試 DocumentToMarkdownOptions.AssetsDirectoryName 設為 ".." 時應拒絕執行並拋出 ArgumentException（選項契約防禦測試）。</summary>
    [TestMethod]
    public void Given_ParentTraversalAssetsDirectoryName_When_ConvertToMarkdown_Then_ThrowsArgumentException()
    {
        // Arrange
        byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord("# Hello");
        var invalidOptions = new DocumentToMarkdownOptions { AssetsDirectoryName = ".." };

        // Act
        Action act = () => MorionMarkdownDocument.ConvertToMarkdown(docx, invalidOptions);

        // Assert
        Assert.ThrowsException<ArgumentException>(act);
    }

    /// <summary>測試傳入非 Flat OPC 之一般 XML（如 SVG 或 HTML）時應拋出 NotSupportedException 而非誤判為 Word（XML 類型防禦測試）。</summary>
    [TestMethod]
    public void Given_NonFlatOpcSvgXmlBytes_When_ConvertToMarkdown_Then_ThrowsNotSupportedException()
    {
        // Arrange
        byte[] svgBytes = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"10\" height=\"10\"/></svg>");

        // Act
        Action act = () => MorionMarkdownDocument.ConvertToMarkdown(svgBytes);

        // Assert
        Assert.ThrowsException<NotSupportedException>(act);
    }

    /// <summary>測試含超過 64 KB 前置影像零件之 Excel Flat OPC XML 仍能正確識別為 Spreadsheet 並解包萃取（Flat OPC 全域掃描與解包回歸測試）。</summary>
    [TestMethod]
    public void Given_LargeLeadingMediaExcelFlatOpcXml_When_ConvertToMarkdown_Then_DetectsSpreadsheetAndUnwrapsWorkbook()
    {
        // Arrange
        byte[] largePng = CreateSamplePng(180, 180);
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("DeepFlat", s =>
            {
                s.Cell("A1", c => c.Text("Key"));
                s.Cell("B1", c => c.Text("Val"));
                s.Cell("A2", c => c.Text("FlatOpc"));
                s.Cell("B2", c => c.Number(42));
                s.AddImage(largePng, fromCol1Based: 1, fromRow1Based: 4, widthPx: 96, heightPx: 96);
            })
            .ToBytes();
        string flatOpcXml = FlatOpcXmlConverter.ToFlatOpcXml(xlsx);

        // Act
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(Encoding.UTF8.GetBytes(flatOpcXml));

        // Assert
        Assert.AreEqual(MarkdownSourceDocumentKind.Spreadsheet, reversed.SourceKind);
        StringAssert.Contains(reversed.Markdown, "## DeepFlat");
        StringAssert.Contains(reversed.Markdown, "| FlatOpc | 42 |");
    }

    /// <summary>測試 MarkdownToWorkbookConverter 對 "="、"==="、"=>" 與 DDE "=cmd|..." 視為純文字安全寫入，且對合法公式與 64 位元長整數精準保留（公式防禦測試）。</summary>
    [TestMethod]
    public void Given_TableWithUnsafeEqualsDde64BitIntAndValidFormula_When_ConvertMarkdownToWorkbook_Then_SafelyStoresLiteralsAndEvaluatesValidFormula()
    {
        // Arrange
        const string md = """
            ## Ledger

            | Token | Value |
            | :--- | ---: |
            | === | 100 |
            | => arrow | 250 |
            | =cmd\|'/C calc'!A0 | 9007199254740993 |
            | Sum | =SUM(B2:B3) |
            """;

        // Act
        byte[] xlsx = MorionMarkdownDocument.ConvertMarkdownToWorkbook(md);

        // Assert
        WorkbookReadData wb = MorionDocument.ReadWorkbook(xlsx);
        WorksheetReadData sheet = wb.Sheets[0];
        Assert.AreEqual("===", sheet.GetCell("A2")!.AsString());
        Assert.IsFalse(sheet.GetCell("A2")!.HasFormula);
        Assert.AreEqual("=> arrow", sheet.GetCell("A3")!.AsString());
        Assert.AreEqual("=cmd|'/C calc'!A0", sheet.GetCell("A4")!.AsString());
        Assert.IsFalse(sheet.GetCell("A4")!.HasFormula, "DDE pipe payload must never be written as an active formula.");
        Assert.IsTrue(sheet.GetCell("B4")!.TryGetInt64(out long bigInt));
        Assert.AreEqual(9007199254740993L, bigInt);
        Assert.IsTrue(sheet.GetCell("B5")!.HasFormula);
    }

    /// <summary>測試含 UTF-8 BOM 與前導空白之 Flat OPC Word XML 能被正確識別並反向萃取為 Markdown（Flat OPC BOM 回歸測試）。</summary>
    [TestMethod]
    public void Given_Utf8BomPrefixedFlatOpcWordXml_When_ConvertToMarkdown_Then_DetectsWordAndExtractsHeading()
    {
        // Arrange
        const string flatOpc = """
            <?xml version="1.0" encoding="utf-8"?>
            <pkg:package xmlns:pkg="http://schemas.microsoft.com/office/2006/xmlPackage">
              <pkg:part pkg:name="/word/document.xml" pkg:contentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml">
                <pkg:xmlData>
                  <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                    <w:body>
                      <w:p>
                        <w:pPr><w:pStyle w:val="Heading1"/></w:pPr>
                        <w:r><w:t>BOM Flat OPC Heading</w:t></w:r>
                      </w:p>
                    </w:body>
                  </w:document>
                </pkg:xmlData>
              </pkg:part>
            </pkg:package>
            """;
        byte[] bom = [0xEF, 0xBB, 0xBF, (byte)'\r', (byte)'\n'];
        byte[] xmlUtf8 = Encoding.UTF8.GetBytes(flatOpc);
        byte[] payload = new byte[bom.Length + xmlUtf8.Length];
        Buffer.BlockCopy(bom, 0, payload, 0, bom.Length);
        Buffer.BlockCopy(xmlUtf8, 0, payload, bom.Length, xmlUtf8.Length);

        // Act
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(payload);

        // Assert
        Assert.AreEqual(MarkdownSourceDocumentKind.Word, reversed.SourceKind);
        StringAssert.Contains(reversed.Markdown, "# BOM Flat OPC Heading");
    }

    #endregion

    #region 正反向高保真度往返測試（PDF、Word、Presentation、Workbook）

    /// <summary>測試 MarkdownToPdfOptions 啟用 EnablePdfUa 且無 YAML Front Matter 時會自動由首個標題補齊文件 Title 並成功產生合規 PDF（PDF/UA 回歸測試）。</summary>
    [TestMethod]
    public void Given_MarkdownWithoutYamlAndEnablePdfUaTrue_When_ConvertMarkdownToPdf_Then_AutoPopulatesTitleAndSucceeds()
    {
        // Arrange
        const string md = "# Accessible Architecture\n\nParagraph with ==highlight== and [Morion](https://morion.dev).\n";
        MarkdownToPdfOptions options = MarkdownToPdfOptions.Default with { EnablePdfUa = true };

        // Act
        byte[] pdfBytes = MorionMarkdownDocument.ConvertMarkdownToPdf(md, options);

        // Assert
        Assert.IsTrue(pdfBytes.Length > 200);
        StringAssert.Contains(MorionDocument.ExtractPdfText(pdfBytes), "Accessible Architecture");
    }

    /// <summary>測試含清單、有序編號、任務清單與超連結之 Markdown 轉為 PDF 再反向轉回 Markdown 時，不產生重複粗體清單符號且保留可點擊連結（PDF 往返回歸測試）。</summary>
    [TestMethod]
    public void Given_MarkdownWithListsTasksAndHyperlink_When_ConvertToPdfAndReverseToMarkdown_Then_PreservesCleanListPrefixesAndLinkUri()
    {
        // Arrange
        const string md = """
            # Release Checklist

            - Alpha feature
            - Beta polish

            1. Build package
            2. Run verifier

            - [x] Zero warnings
            - [ ] Publish docs

            Visit [Morion Portal](https://morion.dev/docs) now.
            """;
        byte[] pdfBytes = MorionMarkdownDocument.ConvertMarkdownToPdf(md);

        // Act
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(pdfBytes);

        // Assert
        Assert.IsFalse(reversed.Markdown.Contains("**-**", StringComparison.Ordinal), "Bold bullet prefix must not leak as **-**.");
        Assert.IsFalse(reversed.Markdown.Contains("**1.**", StringComparison.Ordinal), "Bold number prefix must not leak as **1.**.");
        StringAssert.Contains(reversed.Markdown, "- Alpha feature");
        StringAssert.Contains(reversed.Markdown, "2. Run verifier");
        StringAssert.Contains(reversed.Markdown, "- [x] Zero warnings");
        StringAssert.Contains(reversed.Markdown, "- [ ] Publish docs");
        StringAssert.Contains(reversed.Markdown, "](https://morion.dev/docs)");
    }

    /// <summary>測試 PDF 反向萃取在 ImageMode 為 Omit 時會輸出 HTML 圖片註解且不收集二進位資產（Switch 分支：Omit 模式回歸測試）。</summary>
    [TestMethod]
    public void Given_PdfWithEmbeddedPngAndOmitImageMode_When_ConvertToMarkdown_Then_EmitsHtmlImageCommentAndZeroAssets()
    {
        // Arrange
        byte[] png = CreateSamplePng(12, 12);
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("Figure Page");
                col.Item().Image(png, maxWidthPt: 64);
            }))
            .ToBytes();
        var options = new DocumentToMarkdownOptions { ImageMode = MarkdownExportImageMode.Omit };

        // Act
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(pdfBytes, options);

        // Assert
        Assert.AreEqual(0, reversed.Assets.Count);
        StringAssert.Contains(reversed.Markdown, "<!-- image:");
    }

    /// <summary>測試 Word 正反向轉換能保留螢光筆標記、粗體尾端空白外推、巢狀引用、含括號網址連結及註腳標記（Word 往返回歸測試）。</summary>
    [TestMethod]
    public void Given_MarkdownWithHighlightNestedQuoteParenthesizedUrlAndFootnote_When_ConvertToWordAndBack_Then_PassesOpenXmlAndPreservesSyntax()
    {
        // Arrange
        const string md = """
            # Word Fidelity

            This has ==highlighted words== and [**bold link**](https://en.wikipedia.org/wiki/C_(programming_language))[^1].

            > Outer quote
            > > Nested quote

            Term
            : **Rich** definition

            [^1]: Reference detail.
            """;

        // Act
        byte[] docx = MorionMarkdownDocument.ConvertMarkdownToWord(md);
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(docx);

        // Assert
        using (var ms = new MemoryStream(docx))
        using (var pkg = WordprocessingDocument.Open(ms, false))
        {
            var errors = new OpenXmlValidator().Validate(pkg).ToList();
            Assert.AreEqual(0, errors.Count, string.Join(" | ", errors.Select(e => e.Description)));
        }

        StringAssert.Contains(reversed.Markdown, "==highlighted words==");
        StringAssert.Contains(reversed.Markdown, "<https://en.wikipedia.org/wiki/C_(programming_language)>");
        StringAssert.Contains(reversed.Markdown, "> ");
        StringAssert.Contains(reversed.Markdown, "Rich");
    }

    /// <summary>測試手工建構含尾隨空白粗體 Run 與內嵌註腳參照（w:footnoteReference）之 Word 文件反向轉換時，空白置於星號外且輸出 [^1]（Word XML 細節回歸測試）。</summary>
    [TestMethod]
    public void Given_WordXmlWithTrailingSpaceBoldRunAndFootnoteReference_When_ConvertToMarkdown_Then_PlacesSpaceOutsideAsterisksAndEmitsFootnoteRef()
    {
        // Arrange
        const string flatOpc = """
            <?xml version="1.0" encoding="utf-8"?>
            <pkg:package xmlns:pkg="http://schemas.microsoft.com/office/2006/xmlPackage">
              <pkg:part pkg:name="/word/document.xml" pkg:contentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml">
                <pkg:xmlData>
                  <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                    <w:body>
                      <w:p>
                        <w:r>
                          <w:rPr><w:b/></w:rPr>
                          <w:t xml:space="preserve">Bold </w:t>
                        </w:r>
                        <w:r><w:t>Tail</w:t></w:r>
                        <w:r><w:footnoteReference w:id="1"/></w:r>
                      </w:p>
                    </w:body>
                  </w:document>
                </pkg:xmlData>
              </pkg:part>
              <pkg:part pkg:name="/word/footnotes.xml" pkg:contentType="application/vnd.openxmlformats-officedocument.wordprocessingml.footnotes+xml">
                <pkg:xmlData>
                  <w:footnotes xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                    <w:footnote w:id="1">
                      <w:p><w:r><w:t>First footnote text.</w:t></w:r></w:p>
                    </w:footnote>
                  </w:footnotes>
                </pkg:xmlData>
              </pkg:part>
            </pkg:package>
            """;

        // Act
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(Encoding.UTF8.GetBytes(flatOpc));

        // Assert
        StringAssert.Contains(reversed.Markdown, "**Bold** Tail[^1]");
        StringAssert.Contains(reversed.Markdown, "[^1]: First footnote text.");
    }

    /// <summary>測試簡報投影片同時包含前置 subTitle 與後置 title 形狀時，仍以主標題作為 Markdown 標題且不將主標題降級為清單（投影片標題優先序回歸測試）。</summary>
    [TestMethod]
    public void Given_SlideXmlWithSubTitleBeforePrimaryTitle_When_ConvertToMarkdown_Then_HoistsPrimaryTitleAsSlideHeading()
    {
        // Arrange
        const string flatPpt = """
            <?xml version="1.0" encoding="utf-8"?>
            <pkg:package xmlns:pkg="http://schemas.microsoft.com/office/2006/xmlPackage">
              <pkg:part pkg:name="/ppt/slides/slide1.xml" pkg:contentType="application/vnd.openxmlformats-officedocument.presentationml.slide+xml">
                <pkg:xmlData>
                  <p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                         xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                    <p:cSld>
                      <p:spTree>
                        <p:sp>
                          <p:nvSpPr><p:cNvPr id="2" name="Subtitle 1"/><p:cNvSpPr/><p:nvPr><p:ph type="subTitle"/></p:nvPr></p:nvSpPr>
                          <p:spPr/>
                          <p:txBody><a:bodyPr/><a:p><a:r><a:t>Deck Subtitle</a:t></a:r></a:p></p:txBody>
                        </p:sp>
                        <p:sp>
                          <p:nvSpPr><p:cNvPr id="3" name="Title 1"/><p:cNvSpPr/><p:nvPr><p:ph type="title"/></p:nvPr></p:nvSpPr>
                          <p:spPr/>
                          <p:txBody><a:bodyPr/><a:p><a:r><a:t>Primary Deck Title</a:t></a:r></a:p></p:txBody>
                        </p:sp>
                      </p:spTree>
                    </p:cSld>
                  </p:sld>
                </pkg:xmlData>
              </pkg:part>
            </pkg:package>
            """;

        // Act
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(Encoding.UTF8.GetBytes(flatPpt));

        // Assert
        StringAssert.Contains(reversed.Markdown, "# Primary Deck Title");
        StringAssert.Contains(reversed.Markdown, "- Deck Subtitle");
    }

    /// <summary>測試簡報正反向轉換保留有序編號、任務勾選、段落內混合文字與圖片、超連結及無投影片頁碼雜訊之備忘稿（Presentation 往返回歸測試）。</summary>
    [TestMethod]
    public void Given_SlideWithOrderedTasksInlineImageLinkAndNotes_When_ConvertToPresentationAndBack_Then_PreservesAllContentWithoutSlideNumberNoise()
    {
        // Arrange
        byte[] png = CreateSamplePng(16, 16);
        string imgPath = Path.Combine(TempRoot, "badge.png");
        File.WriteAllBytes(imgPath, png);
        const string md = """
            # Sprint Review

            3. Third milestone
            4. Fourth milestone

            - [x] Shipped engine

            Inline badge ![Badge](badge.png) and [Portal](https://morion.dev)[^1]

            > [!NOTE]
            > Exact speaker note text.

            [^1]: Slide footnote detail.
            """;
        var presOptions = new MarkdownToPresentationOptions { BaseDirectory = TempRoot };

        // Act
        byte[] pptx = MorionMarkdownDocument.ConvertMarkdownToPresentation(md, presOptions);
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(pptx);

        // Assert
        using (var ms = new MemoryStream(pptx))
        using (var pkg = PresentationDocument.Open(ms, false))
        {
            var errors = new OpenXmlValidator().Validate(pkg).ToList();
            Assert.AreEqual(0, errors.Count, string.Join(" | ", errors.Select(e => e.Description)));
        }

        StringAssert.Contains(reversed.Markdown, "3. Third milestone");
        StringAssert.Contains(reversed.Markdown, "[x] Shipped engine");
        StringAssert.Contains(reversed.Markdown, "[Portal](https://morion.dev)");
        StringAssert.Contains(reversed.Markdown, "> Speaker Notes: Exact speaker note text.");
        Assert.IsFalse(reversed.Markdown.Contains("Exact speaker note text. 1\n", StringComparison.Ordinal), "Slide number placeholder must not leak into speaker notes.");
        Assert.AreEqual(1, reversed.Assets.Count);
    }

    /// <summary>測試 Excel 活頁簿含 Subject 中繼資料、日期、布林值、水平對齊、儲存格超連結與內嵌圖片時反向萃取能完整保留（Workbook 反向保真測試）。</summary>
    [TestMethod]
    public void Given_WorkbookWithSubjectDateBoolAlignmentHyperlinkAndImage_When_ConvertToMarkdown_Then_EmitsFormattedGfmAndExtractsImage()
    {
        // Arrange
        byte[] png = CreateSamplePng(16, 16);
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("Ops Report").Author("Morion").Subject("Quarterly KPI"))
            .AddSheet("Metrics", s =>
            {
                s.Cell("A1", c => c.Text("Metric"));
                s.Cell("B1", c => c.Text("Released"));
                s.Cell("C1", c => c.Text("LaunchDate"));
                s.Cell("D1", c => c.Text("Link"));

                s.Cell("A2", c => c.Text("Engine"));
                s.Cell("B2", c => c.Boolean(true).Align(TextAlignment.Center));
                s.Cell("C2", c => c.Date(new DateTime(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc)).Align(TextAlignment.Right));
                s.AddHyperlink("D2", "https://morion.dev/kpi", "Dashboard");
                s.AddImage(png, fromCol1Based: 1, fromRow1Based: 4, widthPx: 48, heightPx: 48);
            })
            .ToBytes();
        var options = new DocumentToMarkdownOptions { ImageMode = MarkdownExportImageMode.EmbeddedBase64 };

        // Act
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(xlsx, options);

        // Assert
        StringAssert.Contains(reversed.Markdown, "subject: Quarterly KPI");
        StringAssert.Contains(reversed.Markdown, "TRUE");
        StringAssert.Contains(reversed.Markdown, "2026-12-25");
        StringAssert.Contains(reversed.Markdown, "[Dashboard](https://morion.dev/kpi)");
        StringAssert.Contains(reversed.Markdown, ":---:");
        StringAssert.Contains(reversed.Markdown, "---:");
        StringAssert.Contains(reversed.Markdown, "data:image/png;base64,");
    }

    /// <summary>測試工作表資料起始於第 600 列且包含動態陣列外溢公式（SEQUENCE）時，在 MaxSpreadsheetRowsPerSheet=50 下仍能完整輸出而非誤判空表（外溢與列數上限回歸測試）。</summary>
    [TestMethod]
    public void Given_WorksheetStartingAtRow600WithDynamicArraySpill_When_ConvertToMarkdownWithMax50Rows_Then_EmitsTableAndSpilledValues()
    {
        // Arrange
        byte[] xlsx = MorionDocument.CreateWorkbook()
            .AddSheet("OffsetSpill", s =>
            {
                s.Cell("A600", c => c.Text("Seq"));
                s.Cell("A601", c => c.Formula("SEQUENCE(3, 1, 10, 5)"));
            })
            .ToBytes();
        var options = new DocumentToMarkdownOptions { MaxSpreadsheetRowsPerSheet = 50 };

        // Act
        DocumentToMarkdownResult reversed = MorionMarkdownDocument.ConvertToMarkdown(xlsx, options);

        // Assert
        Assert.IsFalse(reversed.Markdown.Contains("*Empty sheet*", StringComparison.Ordinal));
        StringAssert.Contains(reversed.Markdown, "| 10 |");
        StringAssert.Contains(reversed.Markdown, "| 15 |");
        StringAssert.Contains(reversed.Markdown, "| 20 |");
    }

    /// <summary>測試 SaveMarkdownAsWordAsync 傳入自訂選項且 BaseDirectory 為 null 時，仍能以 Markdown 檔案所在目錄解析相對圖片（非同步路徑解析回歸測試）。</summary>
    [TestMethod]
    public async Task Given_CustomOptionsWithNullBaseDirectory_When_SaveMarkdownAsWordAsync_Then_ResolvesRelativeImageFromMarkdownDirectory()
    {
        // Arrange
        byte[] png = CreateSamplePng(14, 14);
        string imgPath = Path.Combine(TempRoot, "local.png");
        await File.WriteAllBytesAsync(imgPath, png);
        string mdPath = Path.Combine(TempRoot, "doc.md");
        await File.WriteAllTextAsync(mdPath, "# Local Image\n\n![Local](local.png)\n");
        string docxPath = Path.Combine(TempRoot, "doc.docx");
        var customOpts = new MarkdownToWordOptions { ThemePreset = "FluentLight", BaseDirectory = null };

        // Act
        await MorionMarkdownDocument.SaveMarkdownAsWordAsync(mdPath, docxPath, customOpts);

        // Assert
        DocumentToMarkdownResult reversed = await MorionMarkdownDocument.ConvertToMarkdownAsync(docxPath);
        Assert.AreEqual(1, reversed.Assets.Count);
        CollectionAssert.AreEqual(png, reversed.Assets[0].Bytes);
    }

    #endregion

    #region MarkdownFormattingHelper 與 MarkdownOutlineAndStatsHelper 回歸測試

    /// <summary>測試 MarkdownFormattingHelper.ToggleInlineWrap 以回傳之選取範圍連續切換兩次時會解除包裹而非重複疊加星號（雙重切換回歸測試）。</summary>
    [TestMethod]
    public void Given_WrappedSelectionRangeFromFirstToggle_When_ToggleInlineWrapCalledAgain_Then_UnwrapsBackToOriginalText()
    {
        // Arrange
        const string original = "Hello world!";
        (string wrappedText, int selStart, int selLength) = MarkdownFormattingHelper.ToggleInlineWrap(original, selectionStart: 6, selectionLength: 5, "**", "**");

        // Act
        (string unwrappedText, int newStart, int newLength) = MarkdownFormattingHelper.ToggleInlineWrap(
            wrappedText,
            selStart,
            selLength,
            "**",
            "**");

        // Assert
        Assert.AreEqual(original, unwrappedText);
        Assert.AreEqual(6, newStart);
        Assert.AreEqual(5, newLength);
    }

    /// <summary>測試 MarkdownFormattingHelper.ToggleHeadingAtLine 在 CRLF (\r\n) 換行文本中不會殘留孤立 \r 或破壞換行（CRLF 回歸測試）。</summary>
    [TestMethod]
    public void Given_CrLfMarkdownLines_When_ToggleHeadingAtLineTwice_Then_RestoresCleanCrLfLineWithoutStrayCarriageReturn()
    {
        // Arrange
        const string crlfText = "First\r\nSecond Line\r\nThird";
        (string toggledOnText, int toggledOnCaret) = MarkdownFormattingHelper.ToggleHeadingAtLine(crlfText, caretOffset: 9, level: 2);

        // Act
        (string toggledOffText, _) = MarkdownFormattingHelper.ToggleHeadingAtLine(toggledOnText, toggledOnCaret, level: 2);

        // Assert
        Assert.AreEqual("## Second Line", toggledOnText.Split("\r\n")[1]);
        Assert.AreEqual(crlfText, toggledOffText);
    }

    /// <summary>測試 InferImageExtension 收到 RIFF/WAVE 音訊標頭時不會誤判為 WebP（WAV/AVI 誤判防禦反面測試）。</summary>
    [TestMethod]
    public void Given_RiffWaveHeader_When_InferImageExtension_Then_DoesNotMisclassifyAsWebp()
    {
        // Arrange
        byte[] riffWave = [(byte)'R', (byte)'I', (byte)'F', (byte)'F', 0x24, 0x00, 0x00, 0x00, (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' '];

        // Act
        (string waveExt, _) = MarkdownOutlineAndStatsHelper.InferImageExtension(riffWave, ".bin");

        // Assert
        Assert.AreNotEqual(".webp", waveExt, "RIFF/WAVE bytes must not be misidentified as WebP.");
    }

    /// <summary>測試 InferImageExtension 完整比對 RIFF..WEBP 八個簽章位元組時能正確識別為 WebP（正面測試）。</summary>
    [TestMethod]
    public void Given_GenuineWebpHeader_When_InferImageExtension_Then_ReturnsWebpExtensionAndMime()
    {
        // Arrange
        byte[] riffWebp = [(byte)'R', (byte)'I', (byte)'F', (byte)'F', 0x24, 0x00, 0x00, 0x00, (byte)'W', (byte)'E', (byte)'B', (byte)'P', (byte)'V', (byte)'P', (byte)'8', (byte)'L'];

        // Act
        (string webpExt, string webpMime) = MarkdownOutlineAndStatsHelper.InferImageExtension(riffWebp, ".bin");

        // Assert
        Assert.AreEqual(".webp", webpExt);
        Assert.AreEqual("image/webp", webpMime);
    }

    /// <summary>測試 FormatYamlScalar 與 ParseYamlKeyValues 對含雙引號、反斜線與 YAML 保留字之純量能無損往返（YAML 純量跳脫回歸測試）。</summary>
    [TestMethod]
    public void Given_YamlWithEscapedQuotesBackslashesAndBooleanWord_When_ParseYamlKeyValues_Then_UnescapesScalarsLosslessly()
    {
        // Arrange
        const string trickyTitle = "Say \"Hello\" at C:\\Docs\\Spec: v1";
        string formattedTitle = MarkdownOutlineAndStatsHelper.FormatYamlScalar(trickyTitle);
        string formattedBoolWord = MarkdownOutlineAndStatsHelper.FormatYamlScalar("true");
        string yamlBlock = $"title: {formattedTitle}\nsubject: {formattedBoolWord}";

        // Act
        Dictionary<string, string> parsedYaml = MarkdownOutlineAndStatsHelper.ParseYamlKeyValues(yamlBlock);

        // Assert
        Assert.AreEqual(trickyTitle, parsedYaml["title"]);
        Assert.AreEqual("\"true\"", formattedBoolWord);
        Assert.AreEqual("true", parsedYaml["subject"]);
    }

    /// <summary>測試 MorionMarkdownDocument.ComputeStatistics 會遍歷定義清單與註腳定義內的行內數學式（統計完整性回歸測試）。</summary>
    [TestMethod]
    public void Given_MarkdownWithMathInDefinitionListAndFootnote_When_ComputeStatistics_Then_CountsAllMathExpressions()
    {
        // Arrange
        const string md = """
            # Main Heading

            Engine[^1]
            : High performance $x^2$ core

            [^1]: Footnote with $y^2$ math.
            """;

        // Act
        MarkdownDocumentStats stats = MorionMarkdownDocument.ComputeStatistics(md);

        // Assert
        Assert.AreEqual(2, stats.MathExpressions, "Inline math inside both definition list and footnote definition must be counted.");
    }

    #endregion

    #region 測試輔助方法

    private static byte[] CreateSamplePng(int width, int height)
    {
        byte[] rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            int o = i * 4;
            rgba[o] = 16;
            rgba[o + 1] = 185;
            rgba[o + 2] = 129;
            rgba[o + 3] = 255;
        }

        return MorionGraphicsImageCodecProvider.Default.EncodePng(new DocumentRgbaImage(width, height, rgba, HasNonOpaqueAlpha: false));
    }

    private static void AssertBalancedDelimitersOutsideStrings(string csharpCode)
    {
        Assert.IsFalse(string.IsNullOrWhiteSpace(csharpCode));
        int paren = 0;
        int brace = 0;
        int bracket = 0;
        bool inString = false;
        bool inChar = false;
        bool inLineComment = false;

        for (int i = 0; i < csharpCode.Length; i++)
        {
            char c = csharpCode[i];
            if (inLineComment)
            {
                if (c == '\n') inLineComment = false;
                continue;
            }

            if (inString)
            {
                if (c == '\\') { i++; continue; }
                if (c == '"') inString = false;
                continue;
            }

            if (inChar)
            {
                if (c == '\\') { i++; continue; }
                if (c == '\'') inChar = false;
                continue;
            }

            if (c == '/' && i + 1 < csharpCode.Length && csharpCode[i + 1] == '/')
            {
                inLineComment = true;
                i++;
                continue;
            }

            switch (c)
            {
                case '"': inString = true; break;
                case '\'': inChar = true; break;
                case '(': paren++; break;
                case ')': paren--; Assert.IsTrue(paren >= 0, "Unmatched ')' in generated C#."); break;
                case '{': brace++; break;
                case '}': brace--; Assert.IsTrue(brace >= 0, "Unmatched '}' in generated C#."); break;
                case '[': bracket++; break;
                case ']': bracket--; Assert.IsTrue(bracket >= 0, "Unmatched ']' in generated C#."); break;
            }
        }

        Assert.IsFalse(inString, "Unterminated string literal in generated C#.");
        Assert.AreEqual(0, paren, "Unbalanced parentheses in generated C#.");
        Assert.AreEqual(0, brace, "Unbalanced braces in generated C#.");
        Assert.AreEqual(0, bracket, "Unbalanced brackets in generated C#.");
    }

    #endregion
}
