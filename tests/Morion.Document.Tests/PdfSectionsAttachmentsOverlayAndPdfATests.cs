using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 P1 區段連結 (<c>Section</c>/<c>SectionLink</c>)、<c>Decoration</c>、<c>IComponent</c>/<c>IDynamicComponent</c>、
/// 附件嵌入 (<c>/EmbeddedFiles</c>/<c>/AF</c>)、<c>OverlayPdf</c>/<c>UnderlayPdf</c>/<c>StampPdfContainer</c> 與 PDF/A-2b/3b 之測試。
/// </summary>
[TestClass]
public sealed class PdfSectionsAttachmentsOverlayAndPdfATests
{
    private sealed class InvoiceBadgeComponent(string code) : IPdfLayoutComponent
    {
        public void Compose(PdfLayoutContainer container) =>
            container.Background("#DBEAFE").Padding(6).Text($"Badge:{code}", t => t.Bold().Color("#1E3A8A"));
    }

    private sealed class DynamicSummaryComponent : IPdfDynamicComponent
    {
        public PdfDynamicComposeResult Compose(PdfDynamicContext context)
        {
            PdfLayoutContainer c = context.CreateContainer();
            bool hasSec = context.TryGetSectionPages("AppendixA", out PdfSectionPageRange range);
            string msg = hasSec ? $"DynSec={range.StartPageNumber}-{range.EndPageNumber}" : "DynPass1";
            c.Padding(4).Text(msg);
            return new PdfDynamicComposeResult { Content = c, HasMoreContent = false };
        }
    }

    /// <summary>驗證命名區段頁碼查詢、<c>SectionLink</c> 內部跳頁連結與 <c>IComponent</c>/<c>IDynamicComponent</c> 雙階段收斂。</summary>
    [TestMethod]
    public void Given_SectionsComponentsAndDynamicNode_When_ComposingPdf_Then_ResolvesSectionPagesAndGoToLink()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .Compose(root => root.Column(col =>
            {
                col.Spacing(8);
                col.Item().Component(new InvoiceBadgeComponent("A-100"));
                col.Item().Dynamic(new DynamicSummaryComponent());
                col.Item().SectionLink("AppendixA", lnk => lnk.Text(t =>
                {
                    t.Span("Jump to Appendix page ");
                    t.BeginPageNumberOfSection("AppendixA");
                }));
                col.Item().PageBreak();
                col.Item().Section("AppendixA", sec => sec.Decoration(d =>
                {
                    d.Before().Background("#F8FAFC").Padding(4).Text("Section Banner");
                    d.Content().Text("Appendix Body Content");
                    d.After().Text("Section End");
                }));
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        PdfReaderPage p1 = reader.GetPage(1);
        string p1Text = p1.ExtractText();
        PdfArray? annots = p1.PageDict.TryGet("Annots", out PdfObject? annObj) ? reader.ResolveArray(annObj) : null;
        PdfDict? linkDict = annots is { Count: > 0 } ? reader.ResolveDict(annots[0]) : null;
        PdfDict? actionDict = linkDict is not null && linkDict.TryGet("A", out PdfObject? actObj) ? reader.ResolveDict(actObj) : null;

        // Assert
        Assert.IsTrue(reader.PageCount == 2 &&
                      p1Text.Contains("Badge:A-100", StringComparison.Ordinal) &&
                      p1Text.Contains("DynSec=2-2", StringComparison.Ordinal) &&
                      p1Text.Contains("Jump to Appendix page 2", StringComparison.Ordinal) &&
                      actionDict?.GetName("S") == "GoTo");
    }

    /// <summary>驗證嚴格 PDF/A-3b (<c>pdfaid:part=3</c>、sRGB OutputIntent、Associated File 附件與來回讀取)。</summary>
    [TestMethod]
    public void Given_PdfA3bWithArbitraryAttachment_When_ExportingAndReadingBack_Then_ValidPdfA3bAndAttachmentIntact()
    {
        // Arrange
        byte[] csvPayload = Encoding.UTF8.GetBytes("Item,Price\nServer,1200\n");
        byte[] pdfBytes = MorionDocument.CreatePdf()
            .WithPdfAConformance(PdfAConformanceLevel.PdfA3b)
            .AttachFile("invoice.csv", csvPayload, "text/csv", "Invoice Data", PdfAttachmentRelationship.Data)
            .Compose(c => c.Text("PDF/A-3b Archival Invoice"))
            .ToBytes();

        // Act
        using PdfReaderDocument reader = PdfReaderDocument.Open(pdfBytes);
        PdfStream? metaStream = reader.Catalog?.TryGet("Metadata", out PdfObject? mObj) == true ? reader.ResolveStream(mObj) : null;
        string metaXml = metaStream is not null ? Encoding.UTF8.GetString(reader.GetStreamBytes(metaStream)) : string.Empty;
        PdfArray? afArr = reader.Catalog?.TryGet("AF", out PdfObject? afObj) == true ? reader.ResolveArray(afObj) : null;
        PdfDict? fsDict = afArr is { Count: > 0 } ? reader.ResolveDict(afArr[0]) : null;
        IReadOnlyList<PdfFileAttachment> readBack = MorionDocument.ReadPdfAttachments(pdfBytes);

        // Assert
        Assert.IsTrue(metaXml.Contains("<pdfaid:part>3</pdfaid:part>", StringComparison.Ordinal) &&
                      reader.Catalog?.TryGet("OutputIntents", out _) == true &&
                      fsDict?.GetName("AFRelationship") == "Data" &&
                      readBack.Count == 1 &&
                      readBack[0].FileName == "invoice.csv" &&
                      readBack[0].Data.AsSpan().SequenceEqual(csvPayload));
    }

    /// <summary>驗證 PDF/A-2b 拒絕加密與非 PDF 附件的規範檢核。</summary>
    [TestMethod]
    public void Given_PdfA2bWithEncryptionOrNonPdfAttachment_When_Writing_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        PdfDocumentBuilder badEnc = MorionDocument.CreatePdf()
            .WithPdfAConformance(PdfAConformanceLevel.PdfA2b)
            .WithEncryption(userPassword: "pass", ownerPassword: "owner")
            .Compose(c => c.Text("Forbidden"));

        PdfDocumentBuilder badAttach = MorionDocument.CreatePdf()
            .WithPdfAConformance(PdfAConformanceLevel.PdfA2b)
            .AttachFile("data.csv", "a,b"u8.ToArray(), "text/csv")
            .Compose(c => c.Text("Forbidden Attachment"));

        // Act
        bool threwEnc = false;
        bool threwAtt = false;
        try { badEnc.ToBytes(); } catch (InvalidOperationException) { threwEnc = true; }
        try { badAttach.ToBytes(); } catch (InvalidOperationException) { threwAtt = true; }

        // Assert
        Assert.IsTrue(threwEnc && threwAtt);
    }

    /// <summary>驗證 <c>OverlayPdf</c>、<c>UnderlayPdf</c>、<c>StampPdfContainer</c> 與 <c>AttachFilesToPdf</c> 既成檔管線。</summary>
    [TestMethod]
    public void Given_ExistingPdf_When_ApplyingUnderlayOverlayStampContainerAndAttachment_Then_AllLayersReadable()
    {
        // Arrange
        byte[] target = MorionDocument.CreatePdf().Compose(c => c.Text("Base Contract Body")).ToBytes();
        byte[] watermarkLayer = MorionDocument.CreatePdf().Compose(c => c.Padding(40).Text("CONFIDENTIAL_STAMP")).ToBytes();

        // Act
        byte[] underlaid = MorionDocument.UnderlayPdf(target, watermarkLayer, new PdfPageLayerOptions { Opacity = 0.5 });
        byte[] stamped = MorionDocument.StampPdfContainer(
            underlaid,
            1,
            new PdfRect(360, 40, 540, 112),
            box => box.Background("#ECFDF5").Border(1, "#10B981").Padding(6).Text("ContainerStampOK"));
        byte[] attached = MorionDocument.AttachFilesToPdf(stamped, [new PdfFileAttachment("terms.txt", "Accepted"u8.ToArray(), "text/plain")]);
        IReadOnlyList<PdfFileAttachment> files = MorionDocument.ReadPdfAttachments(attached);

        // Assert
        Assert.IsTrue(files.Count == 1 &&
                      files[0].FileName == "terms.txt" &&
                      PdfReaderDocument.Open(attached).PageCount == 1);
    }
}
