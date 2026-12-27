using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using Morion.Document.Spreadsheet;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class DocumentCSharpExportTests
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(), "MorionDocumentCSharpExportTests");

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
        if (Directory.Exists(TempRoot))
        {
            try
            {
                Directory.Delete(TempRoot, recursive: true);
            }
            catch
            {
                // Best effort cleanup.
            }
        }
    }

    /// <summary>驗證將包含豐富元素與圖片的 Word 文件轉換為 C# 完整類別、方法片段與頂層腳本時結構與資產正確。</summary>
    [DataRow(DocumentCSharpCodeStyle.CompleteClass, DocumentCSharpImageMode.ExternalFileReference)]
    [DataRow(DocumentCSharpCodeStyle.MethodBodySnippet, DocumentCSharpImageMode.EmbeddedBase64)]
    [DataRow(DocumentCSharpCodeStyle.TopLevelProgram, DocumentCSharpImageMode.PlaceholderComment)]
    [TestMethod]
    public void Given_WordDocument_When_ConvertToCSharp_Then_GeneratesExpectedFluentCodeAndAssets(
        DocumentCSharpCodeStyle style,
        DocumentCSharpImageMode imageMode)
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(24, 16);
        var doc = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Quarterly Report").Author("QA Team"))
            .WithHeader("Confidential Header")
            .WithFooter("Page Footer", includePageNumbers: true)
            .AddTitle("2026 Overview")
            .AddHeading("Section One", 1)
            .AddParagraph(p => p.AddRun("Bold lead ", r => r.Bold().Color("#0F6CBD")).AddHyperlink("Docs", "https://example.com"))
            .AddBulletList(l => l.AddItem("Alpha", 0).AddItem("Nested", 1))
            .AddTable(t => t
                .AddHeaderRow(r => r.AddCell("Item").AddCell("Value"))
                .AddRow(r => r.AddCell("CPU", c => c.Bold()).AddCell("98%", c => c.Shading("#EFF6FF"))))
            .AddImage(png, img => img.WidthInches(1.5))
            .AddPageBreak();
        byte[] docxBytes = doc.ToBytes();
        var options = new DocumentCSharpExportOptions
        {
            CodeStyle = style,
            ImageMode = imageMode,
            Namespace = "Acme.Docs",
            ClassName = "ReportBuilder",
            MethodName = "CreateReport"
        };

        // Act
        DocumentCSharpExportResult result = MorionDocument.ConvertToCSharp(docxBytes, options);

        // Assert
        Assert.AreEqual(DocumentCSharpSourceKind.Word, result.SourceKind);
        StringAssert.Contains(result.Code, "MorionDocument.CreateWord()");
        StringAssert.Contains(result.Code, "Quarterly Report");
        StringAssert.Contains(result.Code, "AddTitle(\"2026 Overview\")");
        StringAssert.Contains(result.Code, "AddTable(");

        if (style == DocumentCSharpCodeStyle.CompleteClass)
        {
            StringAssert.Contains(result.Code, "namespace Acme.Docs;");
            StringAssert.Contains(result.Code, "public static class ReportBuilder");
            StringAssert.Contains(result.Code, "public static byte[] CreateReport()");
        }
        else if (style == DocumentCSharpCodeStyle.MethodBodySnippet)
        {
            Assert.IsFalse(result.Code.Contains("namespace ", StringComparison.Ordinal));
            StringAssert.Contains(result.Code, "byte[] documentBytes = doc.ToBytes();");
        }
        else
        {
            StringAssert.Contains(result.Code, "doc.Save(\"generated_document.docx\");");
        }

        if (imageMode == DocumentCSharpImageMode.ExternalFileReference)
        {
            Assert.AreEqual(1, result.Assets.Count);
            StringAssert.Contains(result.Code, "File.ReadAllBytes(\"assets/img_01.png\")");
        }
        else if (imageMode == DocumentCSharpImageMode.EmbeddedBase64)
        {
            Assert.AreEqual(0, result.Assets.Count);
            StringAssert.Contains(result.Code, "Convert.FromBase64String(");
        }
        else
        {
            Assert.AreEqual(0, result.Assets.Count);
            StringAssert.Contains(result.Code, "// [Image placeholder: img_01.png (24x16 px");
        }
    }

    /// <summary>驗證 Flat OPC XML 格式 Word 文件亦可直接轉換為流暢 C# 程式碼。</summary>
    [TestMethod]
    public void Given_FlatOpcWordXml_When_ConvertToCSharp_Then_ProducesWordBuilderCode()
    {
        // Arrange
        string flatOpcXml = MorionDocument.CreateWord()
            .AddHeading("Flat OPC Title", 1)
            .AddParagraph("Roundtrip body text.")
            .ToFlatOpcXml();
        byte[] xmlBytes = System.Text.Encoding.UTF8.GetBytes(flatOpcXml);

        // Act
        DocumentCSharpExportResult result = MorionDocument.ConvertToCSharp(xmlBytes);

        // Assert
        Assert.AreEqual(DocumentCSharpSourceKind.Word, result.SourceKind);
        StringAssert.Contains(result.Code, "MorionDocument.CreateWord()");
        StringAssert.Contains(result.Code, "Flat OPC Title");
        StringAssert.Contains(result.Code, "Roundtrip body text.");
    }

    /// <summary>驗證 Excel 活頁簿轉換為 C# 時能保留工作表、公式、日期、合併儲存格、凍結窗格與列數截斷警告。</summary>
    [TestMethod]
    public void Given_ExcelWorkbook_When_ConvertToCSharp_Then_EmitsSheetsFormulasAndRespectsMaxRows()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(12, 12);
        byte[] xlsxBytes = MorionDocument.CreateWorkbook()
            .WithMetadata(m => m.Title("Sales Ledger"))
            .AddSheet("Revenue", ws => ws
                .WithTabColor("#0F6CBD")
                .FreezeTopRow()
                .AutoFilter("A1:B3")
                .ColumnWidth(1, 22)
                .MergeCells("A1:B1")
                .Cell("A1", c => c.Text("Header Banner").Bold().Fill("#EFF6FF"))
                .Cell("A2", c => c.Integer(100))
                .Cell("B2", c => c.Number(12.5))
                .Cell("A3", c => c.Formula("SUM(A2:B2)"))
                .Cell("B3", c => c.Date(new DateTime(2026, 6, 15, 0, 0, 0, DateTimeKind.Unspecified)))
                .AddImage(png, 3, 2))
            .ToBytes();

        // Act
        DocumentCSharpExportResult full = MorionDocument.ConvertToCSharp(xlsxBytes);
        DocumentCSharpExportResult limited = MorionDocument.ConvertToCSharp(
            xlsxBytes,
            new DocumentCSharpExportOptions { MaxSpreadsheetRowsPerSheet = 2 });

        // Assert
        Assert.AreEqual(DocumentCSharpSourceKind.Spreadsheet, full.SourceKind);
        StringAssert.Contains(full.Code, "MorionDocument.CreateWorkbook()");
        StringAssert.Contains(full.Code, "wb.AddSheet(\"Revenue\"");
        StringAssert.Contains(full.Code, ".FreezePanes(1, 0)");
        StringAssert.Contains(full.Code, ".MergeCells(\"A1:B1\")");
        StringAssert.Contains(full.Code, ".Formula(\"SUM(A2:B2)\")");
        StringAssert.Contains(full.Code, "new DateTime(2026, 6, 15");
        Assert.AreEqual(1, full.Assets.Count);
        Assert.IsTrue(limited.Warnings.Count > 0);
        Assert.IsFalse(limited.Code.Contains("SUM(A2:B2)", StringComparison.Ordinal));
    }

    /// <summary>驗證 PowerPoint 簡報與單頁 .sldx 封裝皆可轉換為正確的 PresentationBuilder C# 程式碼。</summary>
    [TestMethod]
    public void Given_PowerPointPresentationAndSldx_When_ConvertToCSharp_Then_EmitsSlideElements()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(20, 20);
        byte[] pptxBytes = MorionDocument.CreatePresentation()
            .WithSlideSize(SlideSizePreset.Standard4x3)
            .AddSlide(s => s
                .BackgroundColor("#0F172A")
                .AddTextBox("Keynote Headline", 1.0, 0.8, 8.0, 1.0, tb => tb.Bold().FontSize(28).Color("#FFFFFF"))
                .AddShape(ShapeKind.RoundedRectangle, 1.0, 2.2, 3.0, 1.0, sh => sh.Fill("#0F6CBD"))
                .AddTable(1.0, 3.5, 7.5, 2.0, tbl => tbl.AddHeaderRow("KPI", "Result").AddRow("Latency", "12ms"))
                .AddImage(png, 5.5, 2.2, 1.5, 1.5)
                .WithSpeakerNotes("Remember to pause."))
            .ToBytes();
        byte[] sldxBytes = SingleSlidePackageCodec.ExportSlide(pptxBytes, 1);

        // Act
        DocumentCSharpExportResult pptResult = MorionDocument.ConvertToCSharp(pptxBytes);
        DocumentCSharpExportResult sldxResult = MorionDocument.ConvertToCSharp(sldxBytes);

        // Assert
        Assert.AreEqual(DocumentCSharpSourceKind.Presentation, pptResult.SourceKind);
        StringAssert.Contains(pptResult.Code, "MorionDocument.CreatePresentation()");
        StringAssert.Contains(pptResult.Code, "SlideSizePreset.Standard4x3");
        StringAssert.Contains(pptResult.Code, "Keynote Headline");
        StringAssert.Contains(pptResult.Code, "ShapeKind.RoundedRectangle");
        StringAssert.Contains(pptResult.Code, "WithSpeakerNotes(\"Remember to pause.\")");
        Assert.AreEqual(DocumentCSharpSourceKind.Presentation, sldxResult.SourceKind);
        StringAssert.Contains(sldxResult.Code, "Keynote Headline");
    }

    /// <summary>驗證純版面 PDF 與含 AcroForm 表單欄位 PDF 分別生成 Compose 與 AddPage 模式 C# 程式碼。</summary>
    [TestMethod]
    public void Given_ComposableAndAcroFormPdf_When_ConvertToCSharp_Then_SelectsMatchingBuilderPattern()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(18, 14);
        byte[] composablePdf = MorionDocument.CreatePdf()
            .WithPdfVersion(PdfVersion.Pdf20)
            .WithMetadata(m => m.Title("Composable Spec"))
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("Executive Summary").FontSize(18).Bold().Color("#0F6CBD");
                col.Item().LineHorizontal(1.0, "#CBD5E1");
                col.Item().Table(t => t.AddHeaderRow("ColA", "ColB").AddRow("100", "200"));
                col.Item().Image(png, maxWidthPt: 80);
            }))
            .ToBytes();

        byte[] formPdf = MorionDocument.CreatePdf()
            .AddPage(PdfPageSize.LetterPortrait, p => p
                .AddParagraph("Sign below")
                .AddTextField("ApplicantName", "Applicant", "Ada Lovelace"))
            .ToBytes();

        // Act
        DocumentCSharpExportResult compResult = MorionDocument.ConvertToCSharp(composablePdf);
        DocumentCSharpExportResult formResult = MorionDocument.ConvertToCSharp(formPdf);

        // Assert
        Assert.AreEqual(DocumentCSharpSourceKind.Pdf, compResult.SourceKind);
        Assert.AreEqual("Composable", compResult.Statistics["mode"]);
        StringAssert.Contains(compResult.Code, "pdf.WithPdfVersion(PdfVersion.Pdf20);");
        StringAssert.Contains(compResult.Code, "pdf.Compose(root =>");
        StringAssert.Contains(compResult.Code, "Executive Summary");

        Assert.AreEqual(DocumentCSharpSourceKind.Pdf, formResult.SourceKind);
        Assert.AreEqual("PerPage", formResult.Statistics["mode"]);
        StringAssert.Contains(formResult.Code, "pdf.AddPage(PdfPageSize.LetterPortrait");
        StringAssert.Contains(formResult.Code, "AddTextField(\"ApplicantName\"");
    }

    /// <summary>驗證非同步 SaveAsCSharpAsync 能輸出 .cs 與伴隨 assets 圖片並保持 100% 決定性。</summary>
    [TestMethod]
    public async Task Given_Document_When_SaveAsCSharpAsync_Then_WritesCsAndAssetsDeterministically()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(10, 10);
        string inputDocx = Path.Combine(TempRoot, "source.docx");
        string outCs = Path.Combine(TempRoot, "exported", "GeneratedDoc.cs");
        MorionDocument.CreateWord().AddParagraph("Deterministic export").AddImage(png).Save(inputDocx);

        // Act
        DocumentCSharpExportResult r1 = await MorionDocument.SaveAsCSharpAsync(inputDocx, outCs);
        DocumentCSharpExportResult r2 = MorionDocument.ConvertToCSharp(inputDocx);

        // Assert
        Assert.AreEqual(r1.Code, r2.Code);
        Assert.IsTrue(File.Exists(outCs));
        string assetFile = Path.Combine(TempRoot, "exported", "assets", "img_01.png");
        Assert.IsTrue(File.Exists(assetFile));
        CollectionAssert.AreEqual(png, await File.ReadAllBytesAsync(assetFile));
    }

    /// <summary>驗證巨集檔案、路徑逃逸參數與 C# 保留字識別名稱防護。</summary>
    [TestMethod]
    public void Given_InvalidInputsOrReservedKeywords_When_ConvertToCSharp_Then_GuardsHold()
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord().AddParagraph("Safe").ToBytes();
        string macroPath = Path.Combine(TempRoot, "evil.docm");
        File.WriteAllBytes(macroPath, docx);
        var badOptions = new DocumentCSharpExportOptions { AssetsDirectoryName = "../escape" };
        var keywordOptions = new DocumentCSharpExportOptions { Namespace = "class", ClassName = "return", MethodName = "Build" };

        // Act
        bool badValid = badOptions.IsValidSemanticContract(out _);
        DocumentCSharpExportResult sanitized = MorionDocument.ConvertToCSharp(docx, keywordOptions);

        // Assert
        Assert.IsFalse(badValid);
        Assert.ThrowsException<ArgumentException>(() => MorionDocument.ConvertToCSharp(docx, badOptions));
        Assert.ThrowsException<NotSupportedException>(() => MorionDocument.ConvertToCSharp(macroPath));
        StringAssert.Contains(sanitized.Code, "namespace @class;");
        StringAssert.Contains(sanitized.Code, "public static class @return");
    }
}
