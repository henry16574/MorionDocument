using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PresentationBuilderTests
{
    private static readonly string[] SlideBullets = { "WordprocessingML (.docx)", "PresentationML (.pptx)", "SpreadsheetML (.xlsx)" };

    /// <summary>
    /// 測試完整 16:9 簡報（含封面頁、內容頁、卡片、項目符號、幾何圖形、表格、圖片、頁碼與演講者備忘稿）應通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_RichWidescreenPresentationWithNotes_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors()
    {
        // Arrange
        byte[] png = OoxmlTestFixtures.CreateDeterministicPng(48, 32);
        var builder = MorionDocument.CreatePresentation()
            .WithMetadata(m => m
                .Title("Morion Q4 Review")
                .Author("Morion AIVA")
                .CreatedUtc(OoxmlTestFixtures.FixedUtc)
                .ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithSlideSize(SlideSizePreset.Widescreen16x9)
            .WithTheme(t => t
                .PrimaryColor(DocumentFluentPalette.BrandPrimary)
                .AccentColor(DocumentFluentPalette.BrandAccent)
                .BackgroundColor(DocumentFluentPalette.SurfaceCanvas)
                .HeadingFont("Segoe UI")
                .BodyFont("Segoe UI")
                .EastAsiaFont("Microsoft JhengHei"))
            .AddTitleSlide(s => s
                .Title("Morion AIVA Platform")
                .Subtitle("NativeAOT OOXML Reporting Engine")
                .Footer("2026-06-01")
                .WithSpeakerNotes("Welcome everyone to the architecture review."))
            .AddSlide(s => s
                .Title("Key Highlights")
                .AddCard("Zero Dependencies", "Pure .NET 10 BCL with full trim & AOT compatibility.", 0.7, 1.5, 5.7, 1.8)
                .AddCard("Fluent 2 Design", "Consistent palette, cards, and clean whitespace.", 6.9, 1.5, 5.7, 1.8, DocumentFluentPalette.BrandAccent)
                .AddBullets(SlideBullets, 0.7, 3.6, 7.0, 2.8)
                .AddShape(ShapeKind.RoundedRectangle, 8.2, 3.7, 4.4, 1.2, sh => sh
                    .Fill(DocumentFluentPalette.BrandPrimaryTint)
                    .Border(DocumentFluentPalette.BrandPrimary, 1.5)
                    .Text("Validated by OpenXML SDK", DocumentFluentPalette.BrandPrimary, 14, bold: true))
                .WithSlideNumber(true)
                .WithFooter("Morion AIVA Confidential")
                .WithSpeakerNotes("Walk through the three supported formats."))
            .AddSlide(s => s
                .Title("Metrics & Visual")
                .AddTable(0.7, 1.5, 7.5, 3.6, tbl => tbl
                    .AddHeaderRow("Format", "Parts", "Status")
                    .AddRow("DOCX", "document, styles, numbering", "Pass")
                    .AddRow("PPTX", "slides, master, layout, notes", "Pass")
                    .AddRow("XLSX", "sheets, styles, sharedStrings", "Pass"))
                .AddImage(png, 8.6, 1.5, 3.8, 3.6)
                .WithSlideNumber(true));

        // Act
        byte[] pptxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptxBytes, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試 4:3 標準比例且不含備忘稿之簡報應通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    public void Given_Standard4x3PresentationWithoutNotes_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors()
    {
        // Arrange
        var builder = MorionDocument.CreatePresentation()
            .WithSlideSize(SlideSizePreset.Standard4x3)
            .AddSlide(s => s
                .BackgroundColor("FFFFFF")
                .Title("Summary Slide")
                .AddTextBox("Single slide without speaker notes.", 0.7, 1.5, 8.6, 1.0, tb =>
                    tb.FontSize(16).Align(TextAlignment.Center).VerticalAlign(VerticalAlignment.Middle))
                .AddShape(ShapeKind.Ellipse, 4.0, 3.0, 2.0, 2.0, sh => sh.Fill(DocumentFluentPalette.BrandAccent)));

        // Act
        byte[] pptxBytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(pptxBytes, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試所有內建幾何圖形種類皆能產生合法 PresentationML 並通過 OpenXmlValidator Office2021 零錯誤驗證。
    /// </summary>
    [TestMethod]
    [DataRow(ShapeKind.Rectangle)]
    [DataRow(ShapeKind.RoundedRectangle)]
    [DataRow(ShapeKind.Ellipse)]
    [DataRow(ShapeKind.Triangle)]
    [DataRow(ShapeKind.RightArrow)]
    [DataRow(ShapeKind.Diamond)]
    [DataRow(ShapeKind.Star5)]
    [DataRow(ShapeKind.Line)]
    public void Given_AllShapeKinds_When_ValidatingWithOpenXmlSdk_Then_ReturnsZeroErrors(ShapeKind kind)
    {
        // Arrange
        var builder = MorionDocument.CreatePresentation()
            .AddSlide(s => s
                .Title($"Shape {kind}")
                .AddShape(kind, 2.0, 2.0, 3.0, 2.0, sh => sh
                    .Fill(DocumentFluentPalette.BrandPrimary)
                    .Border(DocumentFluentPalette.BrandPrimaryDark, 1.5)));

        // Act
        byte[] bytes = builder.ToBytes();
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(bytes, OoxmlDocumentKind.Presentation);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
    }

    /// <summary>
    /// 測試含演講者備忘稿之簡報應為 notesMaster1.xml 建立獨立 theme2.xml，避免與 slideMaster1.xml 共用 theme1.xml 導致 PowerPoint 開啟失敗。
    /// </summary>
    [TestMethod]
    public void Given_PresentationWithSpeakerNotes_When_InspectingPackageParts_Then_NotesMasterUsesDedicatedTheme2()
    {
        // Arrange
        var builder = MorionDocument.CreatePresentation()
            .AddSlide(s => s.Title("Slide 1").WithSpeakerNotes("Speaker note"));

        // Act
        byte[] pptxBytes = builder.ToBytes();
        using var ms = new MemoryStream(pptxBytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
        ZipArchiveEntry? theme2Entry = zip.GetEntry("ppt/theme/theme2.xml");
        ZipArchiveEntry? notesMasterRelsEntry = zip.GetEntry("ppt/notesMasters/_rels/notesMaster1.xml.rels");
        string? themeTarget = null;
        if (notesMasterRelsEntry is not null)
        {
            using Stream s = notesMasterRelsEntry.Open();
            XDocument relsDoc = OoxmlXmlSecurity.LoadSecureXDocument(s);
            themeTarget = (string?)relsDoc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "Relationship"
                                  && ((string?)e.Attribute("Type") ?? string.Empty).EndsWith("/theme", StringComparison.Ordinal))
                ?.Attribute("Target");
        }

        // Assert
        Assert.IsNotNull(theme2Entry);
        Assert.AreEqual("../theme/theme2.xml", themeTarget);
    }
}
