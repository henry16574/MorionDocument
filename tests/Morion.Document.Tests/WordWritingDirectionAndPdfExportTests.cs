using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Word;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document 1.12.0</c> 之 Word 四向書寫方向（橫式／直式 × 由左而右／由右而左）
/// 與段落級 LTR/RTL 旗標之 OOXML 結構驗證（OpenXmlValidator 零錯誤）、DOM 往返讀取及 PDF 匯出行為。
/// </summary>
[TestClass]
public sealed class WordWritingDirectionAndPdfExportTests
{
    /// <summary>驗證四種 Word 書寫方向與段落級 RTL 皆可通過 ECMA-376 OpenXmlValidator 驗證並正確往返讀取。</summary>
    [DataTestMethod]
    [DataRow(WordWritingDirection.HorizontalLeftToRight)]
    [DataRow(WordWritingDirection.HorizontalRightToLeft)]
    [DataRow(WordWritingDirection.VerticalRightToLeft)]
    [DataRow(WordWritingDirection.VerticalLeftToRight)]
    public void Given_WritingDirectionAndParagraphRtl_When_BuiltAndReadBack_Then_ValidatesAndRoundTrips(WordWritingDirection direction)
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithPageSetup(ps => ps.A4().WithWritingDirection(direction))
            .AddHeading("直橫排版標題 Heading 1", 1)
            .AddParagraph(p => p.AddText("直式與橫式書寫方向測試段落。").RightToLeft(true))
            .AddParagraph("Normal LTR paragraph content.")
            .ToBytes();

        // Act
        List<string> sdkErrors = OoxmlTestFixtures.ValidateWithOpenXmlSdk(docx, OoxmlDocumentKind.Word);
        WordReadDocument readDoc = WordDocumentReader.Read(docx);

        // Assert
        Assert.AreEqual(0, sdkErrors.Count, string.Join(Environment.NewLine, sdkErrors));
        Assert.AreEqual(direction, readDoc.WritingDirection);
        Assert.IsTrue(readDoc.Paragraphs[1].IsRightToLeft);
        Assert.IsFalse(readDoc.Paragraphs[2].IsRightToLeft);
    }

    /// <summary>驗證直式與橫式 RTL Word 文件匯出 PDF 時可正確產生頁面並保留完整文字內容。</summary>
    [DataTestMethod]
    [DataRow(WordWritingDirection.HorizontalRightToLeft)]
    [DataRow(WordWritingDirection.VerticalRightToLeft)]
    [DataRow(WordWritingDirection.VerticalLeftToRight)]
    public void Given_VerticalOrRtlWordDocument_When_ConvertedToPdf_Then_RendersValidPdfPreservingText(WordWritingDirection direction)
    {
        // Arrange
        byte[] docx = MorionDocument.CreateWord()
            .WithPageSetup(ps => ps.A4().WithWritingDirection(direction))
            .AddHeading("Section Title", 1)
            .AddParagraph("Vertical and RTL text sample HelloWorld 2026.")
            .ToBytes();

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(docx);
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        string text = reader.ExtractAllText();

        // Assert
        Assert.IsTrue(reader.PageCount >= 1);
        StringAssert.Contains(text, "Section Title");
        StringAssert.Contains(text, "HelloWorld");
    }
}
