using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Morion.Document.Tests;

[TestClass]
public sealed class WordDocumentBuilderTests
{
    /// <summary>
    /// 測試完整豐富 Word 文件（含標題、多層清單、合併儲存格表格、Callout、程式碼區塊、圖片與頁首頁尾欄位）應通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_RichWordDocument_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(64, 48);
        var builder = MorionDocument.CreateWord()
            .WithMetadata(m => m
                .Title("Morion Architecture Spec")
                .Author("Morion AIVA")
                .Subject("OOXML Word Generation")
                .Keywords("docx,fluent,aot")
                .Description("Deterministic validation fixture")
                .CreatedUtc(OoxmlTestFixtures.FixedUtc)
                .ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithPageSetup(p => p.A4().Portrait().MarginsCm(2.0, 2.0, 2.0, 2.0))
            .WithDefaultFont("Microsoft JhengHei", "Segoe UI", 10.5, DocumentFluentPalette.TextPrimary)
            .WithHeader("Morion AIVA - Technical Report", TextAlignment.Right)
            .WithFooter("Confidential | Page {PAGE} / {NUMPAGES}", TextAlignment.Center)
            .AddTitle("Morion OOXML Engine")
            .AddSubtitle("Pure .NET 10 NativeAOT Fluent Generator")
            .AddHeading("1. Overview", 1)
            .AddParagraph(p => p
                .Align(TextAlignment.Justify)
                .SpacingAfterPt(8)
                .LineSpacing(1.25)
                .AddText("This document verifies ")
                .AddRun("bold & colored", r => r.Bold().Italic().Underline().Color(DocumentFluentPalette.BrandPrimary).FontSize(11))
                .AddText(" and ")
                .AddRun("highlighted", r => r.Strikethrough().Highlight(WordHighlightColor.Yellow).FontFamily("Consolas", "Microsoft JhengHei"))
                .AddLineBreak()
                .AddText("multi-line runs."))
            .AddBulletList(l => l.AddItem("Top bullet", 0).AddItem("Nested bullet", 1))
            .AddNumberedList(l => l.AddItem("Step one", 0).AddItem("Substep A", 1))
            .AddCallout("Design Note", "Zero external NuGet dependencies.", DocumentFluentPalette.BrandPrimary, DocumentFluentPalette.BrandPrimaryTint)
            .AddCodeBlock("var bytes = MorionDocument.CreateWord().AddTitle(\"Hi\").ToBytes();", "csharp")
            .AddHorizontalRule()
            .AddTable(t => t
                .WidthPercent(100)
                .Style(WordTablePreset.HeaderAccent)
                .ColumnWidthsPercent(30, 35, 35)
                .AddHeaderRow("Module", "Status", "Notes")
                .AddRow(r => r
                    .AddCell("Core", c => c.RowSpan(2).VerticalAlign(VerticalAlignment.Middle).Bold())
                    .AddCell("Ready", c => c.Shading(DocumentFluentPalette.SemanticSuccessTint).Color(DocumentFluentPalette.SemanticSuccess))
                    .AddCell("Pure BCL"))
                .AddRow(r => r
                    .AddCell("Merged summary", c => c.ColSpan(2).Align(TextAlignment.Center))))
            .AddImage(png, img => img.MaxWidthInches(3.0).Caption("Figure 1: Deterministic PNG").Align(TextAlignment.Center))
            .AddPageBreak()
            .AddHeading("2. Appendix", 2)
            .AddParagraph("Second page content.");

        // Act
        byte[] docxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docxBytes, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試橫向 Letter 版面配置與自訂表格樣式應產生有效 Word 文件並可透過 MorionDocument.Validate 驗證。
    /// </summary>
    [TestMethod]
    public void Given_LandscapeLetterWordDocument_When_SavingAndValidating_Then_ReportsValid()
    {
        // Arrange
        var builder = MorionDocument.CreateWord()
            .WithPageSetup(p => p.Letter().Landscape().MarginsInches(0.5))
            .WithFooter("Report", TextAlignment.Left, includePageNumbers: true)
            .AddHeading("Landscape Table", 1)
            .AddTable(t => t
                .Style(WordTablePreset.Striped)
                .AddHeaderRow("Col A", "Col B")
                .AddRow("Value 1", "Value 2")
                .AddRow("Value 3", "Value 4"));

        using var ms = new MemoryStream();

        // Act
        builder.Save(ms);
        ms.Position = 0;
        OoxmlValidationReport report = MorionDocument.Validate(ms, OoxmlDocumentKind.Word);

        // Assert
        Assert.IsTrue(report.IsValid, string.Join("; ", report.Issues));
        Assert.AreEqual(OoxmlDocumentKind.Word, report.DetectedKind);
    }

    /// <summary>
    /// 測試所有 Word 表格預設樣式 (Plain, Grid, FluentCard, Striped, HeaderAccent) 皆應通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    [DataRow(WordTablePreset.Plain)]
    [DataRow(WordTablePreset.Grid)]
    [DataRow(WordTablePreset.FluentCard)]
    [DataRow(WordTablePreset.Striped)]
    [DataRow(WordTablePreset.HeaderAccent)]
    public void Given_TablePreset_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors(WordTablePreset preset)
    {
        // Arrange
        var builder = MorionDocument.CreateWord()
            .AddTable(t => t
                .Style(preset)
                .AddHeaderRow("Name", "Value")
                .AddRow("Alpha", "100")
                .AddRow("Beta", "200"));

        // Act
        byte[] bytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Word);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }
}
