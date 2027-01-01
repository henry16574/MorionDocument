using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Word;

namespace Morion.Document.Tests;

[TestClass]
public sealed class PdfUaTaggedAndPdfAAllLevelsTests
{
    /// <summary>
    /// 測試啟用 PDF/UA 無障礙規範與語意標籤排版時應完整輸出 <c>/StructTreeRoot</c>、<c>/ParentTree</c>、<c>/Lang</c> 與 MCID 標記串流（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_PdfUaAndTaggedCompose_When_Built_Then_EmitsStructTreeRootParentTreeLangAndMcidStreams()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Annual Accessibility Report").Author("Morion AIVA"))
            .WithPdfUaConformance("zh-TW", enable: true)
            .UseObjectStreams(false)
            .WithHeader(h => h.Padding(8).Text(t => t.Span("Running Header").FontSize(9)))
            .WithFooter(f => f.Padding(8).Text(t =>
            {
                t.Span("Page ").FontSize(9);
        // Act
                t.CurrentPageNumber().FontSize(9);
            }))
            .Compose(root =>
            {
                root.Column(col =>
                {
                    col.Spacing(10);
                    col.Item().SemanticHeading(1).Text(t => t.Span("Section Title").FontSize(18).Bold());
                    col.Item().SemanticParagraph().Text(t => t.Span("Accessible paragraph body text."));
                    col.Item().SemanticArtifact("Decorative").Text(t => t.Span("--- Decorative Divider ---"));
                    col.Item().SemanticTable().LayoutTable(tbl =>
                    {
                        tbl.ColumnsDefinition(c =>
                        {
                            c.RelativeColumn(1);
                            c.RelativeColumn(1);
                        });
                        tbl.Header(h =>
                        {
                            h.Cell().Padding(4).Text(t => t.Span("Column A").Bold());
                            h.Cell().Padding(4).Text(t => t.Span("Column B").Bold());
                        });
                        tbl.Cell().Padding(4).Text(t => t.Span("Val 1"));
                        tbl.Cell().Padding(4).Text(t => t.Span("Val 2"));
                    });
                });
            })
            .ToBytes();

        string ascii = Encoding.Latin1.GetString(pdf);
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdf);
        string content = ReadPageStreamAscii(reader, 1);

        // Assert
        Assert.IsTrue(ascii.Contains("/StructTreeRoot", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/MarkInfo << /Marked true >>", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/Lang (zh-TW)", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/DisplayDocTitle true", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/ParentTree", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/Tabs /S", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/StructParents 0", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/S /H1", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/S /Table", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/S /TR", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/S /TH", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("/S /TD", StringComparison.Ordinal));
        Assert.IsTrue(ascii.Contains("pdfuaid:part", StringComparison.Ordinal));
        Assert.AreEqual(1, reader.PageCount);
        Assert.IsTrue(content.Contains("BDC", StringComparison.Ordinal));
        Assert.IsTrue(content.Contains("EMC", StringComparison.Ordinal));
        Assert.IsTrue(content.Contains("/Artifact", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試啟用 PDF/UA 規範卻未設定文件標題時，建置應立即拒絕並拋出 <see cref="InvalidOperationException"/>（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_PdfUaWithoutTitle_When_Built_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithPdfUaConformance("en-US", enable: true)
            .Compose(r => r.Text("Missing title"));

        // Act & Assert
        Assert.ThrowsException<InvalidOperationException>(() => builder.ToBytes());
    }

    /// <summary>
    /// 測試所有 PDF/A-2 與 PDF/A-3 相容性等級皆輸出正確之 XMP <c>pdfaid:part</c>、<c>pdfaid:conformance</c> 與標籤結構樹（正面測試）
    /// </summary>
    [TestMethod]
    [DataRow(PdfAConformanceLevel.PdfA2b, "2", "B")]
    [DataRow(PdfAConformanceLevel.PdfA2u, "2", "U")]
    [DataRow(PdfAConformanceLevel.PdfA2a, "2", "A")]
    [DataRow(PdfAConformanceLevel.PdfA3b, "3", "B")]
    [DataRow(PdfAConformanceLevel.PdfA3u, "3", "U")]
    [DataRow(PdfAConformanceLevel.PdfA3a, "3", "A")]
    public void Given_AllPdfALevels_When_Built_Then_EmitsExactXmpPartAndConformance(
        PdfAConformanceLevel level, string expectedPart, string expectedConf)
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Archival Conformance Specimen"))
            .WithPdfAConformance(level)
            .Compose(r => r.Text(t => t.Span($"Conformance {level}")))
            .ToBytes();
        // Act
        string text = Encoding.UTF8.GetString(pdf);
        bool expectsTagged = level is PdfAConformanceLevel.PdfA2a or PdfAConformanceLevel.PdfA3a;

        // Assert
        Assert.IsTrue(text.Contains($"<pdfaid:part>{expectedPart}</pdfaid:part>", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains($"<pdfaid:conformance>{expectedConf}</pdfaid:conformance>", StringComparison.Ordinal));
        Assert.IsTrue(text.Contains("/OutputIntents", StringComparison.Ordinal));
        Assert.AreEqual(expectsTagged, text.Contains("/StructTreeRoot", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試附加 Factur-X / ZUGFeRD 電子發票 XML 時應自動設定 PDF/A-3u、<c>/AFRelationship /Alternative</c> 與擴充 XMP 結構描述（正面測試）
    /// </summary>
    [TestMethod]
    public void Given_FacturXElectronicInvoice_When_Attached_Then_ConfiguresPdfA3uAfAlternativeAndXmpSchema()
    {
        // Arrange
        const string invoiceXml = "<rsm:CrossIndustryInvoice xmlns:rsm=\"urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100\"><ID>INV-2026-001</ID></rsm:CrossIndustryInvoice>";

        // Act
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("ZUGFeRD Invoice INV-2026-001").Author("Morion ERP"))
            .UseObjectStreams(false)
            .WithFacturXInvoice(invoiceXml, PdfFacturXProfile.En16931, "factur-x.xml")
            .Compose(r => r.Text(t => t.Span("Invoice INV-2026-001")))
            .ToBytes();
        string raw = Encoding.UTF8.GetString(pdf);

        // Assert
        Assert.IsTrue(raw.Contains("<pdfaid:part>3</pdfaid:part>", StringComparison.Ordinal));
        Assert.IsTrue(raw.Contains("<fx:DocumentFileName>factur-x.xml</fx:DocumentFileName>", StringComparison.Ordinal));
        Assert.IsTrue(raw.Contains("<fx:ConformanceLevel>EN 16931</fx:ConformanceLevel>", StringComparison.Ordinal));
        Assert.IsTrue(raw.Contains("pdfaExtension", StringComparison.Ordinal));
        Assert.IsTrue(raw.Contains("/AFRelationship /Alternative", StringComparison.Ordinal));
        Assert.IsTrue(raw.Contains("/EmbeddedFiles", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試於 PDF/A-2a 等級下附加非 PDF 格式之 XML 檔案時應依 ISO 19005-2 規範拒絕並拋出 <see cref="InvalidOperationException"/>（反面測試）
    /// </summary>
    [TestMethod]
    public void Given_PdfA2aWithXmlAttachment_When_Built_Then_RejectsNonPdfAttachment()
    {
        // Arrange
        byte[] xml = Encoding.UTF8.GetBytes("<note>Invalid for PDF/A-2a</note>");
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Rejected Attachment Test"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA2a)
            .AttachFile("data.xml", xml, "application/xml")
            .Compose(r => r.Text("Body"));

        // Act & Assert
        Assert.ThrowsException<InvalidOperationException>(() => builder.ToBytes());
    }

    private static string ReadPageStreamAscii(PdfReaderDocument reader, int page1Based)
    {
        PdfReaderPage page = reader.GetPage(page1Based);
        if (!page.PageDict.TryGet("Contents", out PdfObject? rawContents)) return string.Empty;
        PdfStream? stm = reader.ResolveStream(rawContents);
        return stm is null ? string.Empty : Encoding.Latin1.GetString(reader.GetStreamBytes(stm));
    }
}
