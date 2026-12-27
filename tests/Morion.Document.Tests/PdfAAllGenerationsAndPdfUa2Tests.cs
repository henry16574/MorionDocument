using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 PDF/A-1b/1a（PDF 1.4、零透明與經典 xref）、PDF/A-4/4f/4e（PDF 2.0）與 PDF/UA-2（ISO 14289-2 標準結構命名空間）的產生與合規預檢。
/// </summary>
[TestClass]
public sealed class PdfAAllGenerationsAndPdfUa2Tests
{
    /// <summary>
    /// 測試啟用 PdfA1b 時，輸出應為 PDF 1.4、無 XRef 串流且通過 PdfA1b 預檢（Switch 分支：PdfA1b）。
    /// </summary>
    [TestMethod]
    public void Given_PdfA1bProfile_When_BuildAndAudit_Then_EmitsPdf14ClassicXrefAndPassesAudit()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Archive 1b").Author("Morion"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA1b)
            .Compose(c => c.Text("ISO 19005-1 PDF/A-1b archival body."));

        // Act
        byte[] pdf = builder.ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA1b);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings.Select(f => f.Message)));
        Assert.AreEqual(0, report.ErrorCount);
        Assert.IsTrue(Encoding.ASCII.GetString(pdf, 0, 8).StartsWith("%PDF-1.4", StringComparison.Ordinal));
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdf);
        Assert.IsFalse(doc.UsesXrefStream);
    }

    /// <summary>
    /// 測試啟用 PdfA1a 時，輸出應含 Tagged PDF /StructTreeRoot 且通過 PdfA1a 預檢（Switch 分支：PdfA1a）。
    /// </summary>
    [TestMethod]
    public void Given_PdfA1aProfile_When_BuildAndAudit_Then_EmitsTaggedPdf14AndPassesAudit()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Archive 1a").Author("Morion"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA1a)
            .WithTaggedPdf(true, "en-US")
            .Compose(c => c.Column(col =>
            {
                col.Item().SemanticHeading(1).Text("Section 1");
                col.Item().SemanticParagraph().Text("Accessible archival paragraph.");
            }));

        // Act
        byte[] pdf = builder.ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA1a);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings.Select(f => f.Message)));
        Assert.IsTrue(report.HasStructTreeRoot);
        Assert.IsTrue(report.HasMarkInfoMarked);
        Assert.IsTrue(report.HasLang);
    }

    /// <summary>
    /// 測試在 PdfA1b 文件嵌入含 Alpha 通道之 PNG 圖片時，引擎應自動白底平面化不輸出 /SMask 並通過零透明稽核。
    /// </summary>
    [TestMethod]
    public void Given_AlphaPngInPdfA1b_When_BuildAndAudit_Then_FlattensAlphaAndPassesZeroTransparencyAudit()
    {
        // Arrange
        byte[] alphaPng = Build2x2RgbaPng();
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Alpha Flatten"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA1b)
            .Compose(c => c.Column(col =>
            {
                col.Item().Text("Logo below:");
                col.Item().Image(alphaPng, 64, 64);
            }));

        // Act
        byte[] pdf = builder.ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA1b);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings.Select(f => f.Message)));
        Assert.IsFalse(Encoding.Latin1.GetString(pdf).Contains("/SMask", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試在 PdfA1b 模式附加檔案時，應拋出 InvalidOperationException（ISO 19005-1 禁止附件反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_PdfA1bWithAttachment_When_ToBytes_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Invalid 1b Attachment"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA1b)
            .AttachFile("note.txt", Encoding.UTF8.GetBytes("hello"), "text/plain")
            .AddParagraph("Body");

        // Act
        Action act = () => builder.ToBytes();

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>
    /// 測試以 PdfA1b 預檢包含 XRef 串流與半透明 ExtGState 的標準 PDF 1.7 文件時，應回報版本、XRef 與透明違規（反面稽核測試）。
    /// </summary>
    [TestMethod]
    public void Given_StandardPdf17WithXrefStream_When_AuditedAsPdfA1b_Then_ReportsVersionXrefAndTransparencyErrors()
    {
        // Arrange
        byte[] pdf17 = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Standard 1.7"))
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Plain 1.7")
            .ToBytes();

        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf17, PdfConformanceProfile.PdfA1b);

        // Assert
        Assert.IsFalse(report.IsCompliant);
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFA1-VER-001"));
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFA1-XREF-001"));
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFA1-TRANS-001"));
    }

    /// <summary>
    /// 測試啟用 PdfA4 時，輸出應為 PDF 2.0、XMP 含 pdfaid:rev=2020 且通過 PdfA4 預檢（Switch 分支：PdfA4）。
    /// </summary>
    [TestMethod]
    public void Given_PdfA4Profile_When_BuildAndAudit_Then_EmitsPdf20WithRev2020AndPassesAudit()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Archive 4").Author("Morion"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA4)
            .Compose(c => c.Text("ISO 19005-4 PDF/A-4 body."));

        // Act
        byte[] pdf = builder.ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA4);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings.Select(f => f.Message)));
        Assert.IsTrue(Encoding.ASCII.GetString(pdf, 0, 8).StartsWith("%PDF-2.0", StringComparison.Ordinal));
    }

    /// <summary>
    /// 測試啟用 PdfA4f 並附加 XML 關聯檔時，應寫入 /AF 與 pdfaid:conformance=F 並通過 PdfA4f 預檢（Switch 分支：PdfA4f）。
    /// </summary>
    [TestMethod]
    public void Given_PdfA4fWithXmlAttachment_When_BuildAndAudit_Then_PassesAudit()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Archive 4f"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA4f)
            .AttachFile("data.xml", Encoding.UTF8.GetBytes("<data/>"), "text/xml", relationship: PdfAttachmentRelationship.Data)
            .Compose(c => c.Text("PDF/A-4f with associated XML file."));

        // Act
        byte[] pdf = builder.ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA4f);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings.Select(f => f.Message)));
        Assert.AreEqual(0, report.ErrorCount);
    }

    /// <summary>
    /// 測試啟用 PdfA4e 工程設定檔時，應寫入 pdfaid:conformance=E 並通過 PdfA4e 預檢（Switch 分支：PdfA4e）。
    /// </summary>
    [TestMethod]
    public void Given_PdfA4eProfile_When_BuildAndAudit_Then_PassesAudit()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Archive 4e"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA4e)
            .AttachFile("model.step", Encoding.UTF8.GetBytes("ISO-10303-21;"), "application/step", relationship: PdfAttachmentRelationship.Supplement)
            .Compose(c => c.Text("PDF/A-4e engineering specification."));

        // Act
        byte[] pdf = builder.ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA4e);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings.Select(f => f.Message)));
        Assert.AreEqual(0, report.ErrorCount);
    }

    /// <summary>
    /// 測試純 PdfA4（非 4f/4e）附加非 PDF 檔案時，應拋出 InvalidOperationException（反面限制測試）。
    /// </summary>
    [TestMethod]
    public void Given_PlainPdfA4WithNonPdfAttachment_When_ToBytes_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Invalid 4 Attachment"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA4)
            .AttachFile("payload.json", Encoding.UTF8.GetBytes("{}"), "application/json")
            .AddParagraph("Body");

        // Act
        Action act = () => builder.ToBytes();

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    /// <summary>
    /// 測試啟用 PdfUa2 時，輸出應為 PDF 2.0、含 ISO 32000-2 標準結構命名空間與 pdfuaid:rev=2024 並通過 PdfUa2 預檢（Switch 分支：PdfUa2）。
    /// </summary>
    [TestMethod]
    public void Given_PdfUa2Profile_When_BuildAndAudit_Then_EmitsPdf20NamespaceAndPassesAudit()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Accessible UA-2 Report"))
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa2, "zh-TW")
            .Compose(c => c.Column(col =>
            {
                col.Item().SemanticHeading(1).Text("無障礙標題");
                col.Item().SemanticParagraph().Text("符合 ISO 14289-2 標準之內文。");
            }));

        // Act
        byte[] pdf = builder.ToBytes();
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfUa2);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join(" | ", report.Findings.Select(f => f.Message)));
        Assert.IsTrue(Encoding.ASCII.GetString(pdf, 0, 8).StartsWith("%PDF-2.0", StringComparison.Ordinal));
        Assert.IsTrue(report.HasStructTreeRoot);
    }

    /// <summary>
    /// 測試將 PDF/UA-1 文件送入 PdfUa2 稽核器時，應回報版本、XMP 與命名空間缺失違規（反面稽核測試）。
    /// </summary>
    [TestMethod]
    public void Given_PdfUa1Document_When_AuditedAsPdfUa2_Then_ReportsNamespaceAndVersionErrors()
    {
        // Arrange
        byte[] ua1Pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("UA-1 Only"))
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa1, "en-US")
            .Compose(c => c.Text("UA-1 content"))
            .ToBytes();

        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(ua1Pdf, PdfConformanceProfile.PdfUa2);

        // Assert
        Assert.IsFalse(report.IsCompliant);
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFUA2-VER-001"));
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFUA2-XMP-001"));
        Assert.IsTrue(report.Findings.Any(f => f.RuleId == "PDFUA2-NS-001"));
    }

    /// <summary>
    /// 測試同時設定衝突的 PdfA1b 與 PdfUa2 時，應於建檔驗證階段拋出 InvalidOperationException（邊界衝突測試）。
    /// </summary>
    [TestMethod]
    public void Given_ConflictingPdfA1bAndPdfUa2_When_ToBytes_Then_ThrowsInvalidOperationException()
    {
        // Arrange
        PdfDocumentBuilder builder = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Conflict"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA1b)
            .WithPdfUaConformance(PdfUaConformanceLevel.PdfUa2, "en-US")
            .AddParagraph("Body");

        // Act
        Action act = () => builder.ToBytes();

        // Assert
        Assert.ThrowsException<InvalidOperationException>(act);
    }

    private static byte[] Build2x2RgbaPng()
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), 2);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), 2);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        WritePngChunk(ms, "IHDR", ihdr);

        byte[] raw =
        [
            0, 255, 0, 0, 128,   0, 255, 0, 255,
            0, 0, 0, 255, 64,    255, 255, 0, 0
        ];
        using var idatMs = new MemoryStream();
        using (var zlib = new ZLibStream(idatMs, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }
        WritePngChunk(ms, "IDAT", idatMs.ToArray());
        WritePngChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream ms, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        ms.Write(len);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        ms.Write(typeBytes);
        if (data.Length > 0) ms.Write(data);

        uint crc = ComputeCrc32(typeBytes, data);
        BinaryPrimitives.WriteUInt32BigEndian(len, crc);
        ms.Write(len);
    }

    private static uint ComputeCrc32(byte[] a, byte[] b)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte v in a) crc = UpdateCrc(crc, v);
        foreach (byte v in b) crc = UpdateCrc(crc, v);
        return crc ^ 0xFFFFFFFFu;

        static uint UpdateCrc(uint c, byte v)
        {
            c ^= v;
            for (int i = 0; i < 8; i++)
                c = (c & 1) != 0 ? (c >> 1) ^ 0xEDB88320u : (c >> 1);
            return c;
        }
    }
}
