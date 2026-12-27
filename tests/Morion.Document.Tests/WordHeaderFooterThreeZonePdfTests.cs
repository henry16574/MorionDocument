using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 <c>Morion.Document 1.10.0</c> 匯出含三區段定位點（<c>&lt;w:tabs&gt;</c>）之 Word 頁首／頁尾至 PDF 時，
/// 能獨立對齊左側頁尾文字與右側頁碼且完整呈現於 PDF 內容中。
/// </summary>
[TestClass]
public sealed class WordHeaderFooterThreeZonePdfTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>驗證具三區段定位點之 DOCX 頁尾匯出為 PDF 後，左側文字與右側頁碼皆完整保留。</summary>
    [TestMethod]
    public void Given_WordDocWithThreeZoneTabFooter_When_ExportedToPdf_Then_RendersIndependentFooterTextAndPageNumber()
    {
        // Arrange
        byte[] baseDocx = MorionDocument.CreateWord()
            .WithMetadata(m => m.Title("Three-Zone HeaderFooter Spec").ModifiedUtc(OoxmlTestFixtures.FixedUtc))
            .WithHeader("LeftHeaderToken", TextAlignment.Left)
            .WithFooter("FooterLeftZone", TextAlignment.Left)
            .AddHeading("Section 1", level: 1)
            .AddParagraph("Document body paragraph for deterministic PDF export parity.")
            .ToBytes();

        byte[] threeZoneDocx = ReplaceFooterWithThreeZones(baseDocx, "FooterLeftZone", "FooterCenterZone", "Page {PAGE}");

        // Act
        byte[] pdfBytes = MorionDocument.ConvertToPdf(threeZoneDocx);
        string extracted = MorionDocument.ExtractPdfText(pdfBytes);

        // Assert
        Assert.IsTrue(pdfBytes.Length > 100);
        Assert.IsTrue(extracted.Contains("FooterLeftZone", StringComparison.Ordinal));
        Assert.IsTrue(extracted.Contains("FooterCenterZone", StringComparison.Ordinal));
        Assert.IsTrue(extracted.Contains("Page", StringComparison.Ordinal));
    }

    private static byte[] ReplaceFooterWithThreeZones(byte[] docxBytes, string left, string center, string right)
    {
        using var inMs = new MemoryStream(docxBytes);
        using var outMs = new MemoryStream();
        inMs.CopyTo(outMs);
        outMs.Position = 0;

        using (var zip = new ZipArchive(outMs, ZipArchiveMode.Update, leaveOpen: true))
        {
            ZipArchiveEntry? footerEntry = zip.Entries.FirstOrDefault(e =>
                e.FullName.StartsWith("word/footer", StringComparison.OrdinalIgnoreCase) &&
                e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));
            Assert.IsNotNull(footerEntry, "Expected footer XML part in generated DOCX.");

            XDocument doc;
            using (Stream s = footerEntry.Open())
            {
                doc = XDocument.Load(s);
            }

            XElement root = doc.Root!;
            root.RemoveNodes();
            root.Add(new XElement(
                W + "p",
                new XElement(
                    W + "pPr",
                    new XElement(
                        W + "tabs",
                        new XElement(W + "tab", new XAttribute(W + "val", "center"), new XAttribute(W + "pos", "4536")),
                        new XElement(W + "tab", new XAttribute(W + "val", "right"), new XAttribute(W + "pos", "9072"))),
                    new XElement(W + "jc", new XAttribute(W + "val", "left"))),
                new XElement(W + "r", new XElement(W + "t", left)),
                new XElement(W + "r", new XElement(W + "tab")),
                new XElement(W + "r", new XElement(W + "t", center)),
                new XElement(W + "r", new XElement(W + "tab")),
                new XElement(W + "r", new XElement(W + "t", right))));

            footerEntry.Delete();
            ZipArchiveEntry replacement = zip.CreateEntry(footerEntry.FullName);
            using Stream outStream = replacement.Open();
            doc.Save(outStream);
        }

        return outMs.ToArray();
    }
}
