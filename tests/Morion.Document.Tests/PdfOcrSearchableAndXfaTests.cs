using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Ocr;
using Morion.Document.Pdf.Xfa;
using NSubstitute;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證可插拔 OCR 雙層可搜尋 PDF（<c>3 Tr</c> 隱形文字圖層）與 XXE 安全防護之 XFA 表單檢視、填充與平面化轉換。
/// </summary>
[TestClass]
public sealed class PdfOcrSearchableAndXfaTests
{
    /// <summary>驗證純圖片掃描 PDF 透過 IPdfOcrEngine 注入 3 Tr 隱形文字層後可正確擷取文字並保留原始影像。</summary>
    [TestMethod]
    public async Task Given_ImageOnlyPdf_When_MakePdfSearchableAsync_Then_InjectsInvisibleTextLayerAndPreservesImage()
    {
        // Arrange
        byte[] scanPng = CreateSolidPng(8, 8);
        byte[] scanPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithFooter(string.Empty, includePageNumbers: false)
            .Compose(c => c.Image(scanPng, 160.0, 80.0))
            .ToBytes();
        var engine = Substitute.For<IPdfOcrEngine>();
        engine.RecognizePageAsync(Arg.Any<PdfOcrPageInput>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                PdfOcrPageInput input = ci.Arg<PdfOcrPageInput>();
                return new PdfOcrPageResult(input.PageNumber,
                [
                    new PdfOcrWord("MORION-INVOICE", 0.10, 0.20, 0.30, 0.05, 0.96),
                    new PdfOcrWord("TOTAL-990", 0.50, 0.20, 0.25, 0.05, 0.92)
                ]);
            });

        // Act
        byte[] searchable = await MorionDocument.MakePdfSearchableAsync(scanPdf, engine);

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(searchable);
        string text = doc.GetPage(1).ExtractText();
        StringAssert.Contains(text, "MORION-INVOICE");
        StringAssert.Contains(text, "TOTAL-990");
        Assert.AreEqual(1, doc.GetPage(1).GetImages().Count);
        await engine.Received(1).RecognizePageAsync(
            Arg.Is<PdfOcrPageInput>(p => p.PageNumber == 1 && p.Images.Count == 1),
            Arg.Any<CancellationToken>());
    }

    /// <summary>驗證 SkipPagesWithExistingText 為 true 時會略過已具原生文字之頁面，不重複呼叫 OCR 引擎。</summary>
    [TestMethod]
    public async Task Given_PdfWithExistingText_When_SkipPagesWithExistingTextTrue_Then_SkipsOcrEngineCall()
    {
        // Arrange
        byte[] textPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .AddParagraph("Native selectable PDF text")
            .ToBytes();
        var engine = Substitute.For<IPdfOcrEngine>();
        var options = new PdfOcrSearchableOptions { SkipPagesWithExistingText = true };

        // Act
        byte[] result = await MorionDocument.MakePdfSearchableAsync(textPdf, engine, options);

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(result);
        StringAssert.Contains(doc.GetPage(1).ExtractText(), "Native selectable PDF text");
        await engine.DidNotReceive().RecognizePageAsync(Arg.Any<PdfOcrPageInput>(), Arg.Any<CancellationToken>());
    }

    /// <summary>驗證 MinimumConfidence 會過濾低於門檻之 OCR 字詞，僅寫入高信心文字。</summary>
    [TestMethod]
    public async Task Given_LowConfidenceOcrWord_When_MinimumConfidenceConfigured_Then_FiltersOutWeakWords()
    {
        // Arrange
        byte[] scanPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithFooter(string.Empty, includePageNumbers: false)
            .Compose(c => c.Image(CreateSolidPng(4, 4), 100.0, 50.0))
            .ToBytes();
        var engine = Substitute.For<IPdfOcrEngine>();
        engine.RecognizePageAsync(Arg.Any<PdfOcrPageInput>(), Arg.Any<CancellationToken>())
            .Returns(new PdfOcrPageResult(1,
            [
                new PdfOcrWord("NOISY-TOKEN", 0.10, 0.20, 0.20, 0.05, 0.35),
                new PdfOcrWord("VERIFIED-OK", 0.10, 0.40, 0.20, 0.05, 0.88)
            ]));
        var options = new PdfOcrSearchableOptions { MinimumConfidence = 0.70 };

        // Act
        byte[] searchable = await MorionDocument.MakePdfSearchableAsync(scanPdf, engine, options);

        // Assert
        using PdfReaderDocument doc = PdfReaderDocument.Open(searchable);
        string text = doc.GetPage(1).ExtractText();
        StringAssert.Contains(text, "VERIFIED-OK");
        Assert.IsFalse(text.Contains("NOISY-TOKEN", StringComparison.Ordinal));
    }

    /// <summary>驗證 ExtractPdfTextWithOcrAsync 可對原生文字頁直接擷取（UsedOcr=false），對掃描頁回退 OCR（UsedOcr=true）。</summary>
    [TestMethod]
    public async Task Given_MixedNativeAndScannedPages_When_ExtractPdfTextWithOcrAsync_Then_CombinesBothSourcesAccurately()
    {
        // Arrange
        byte[] mixedPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithFooter(string.Empty, includePageNumbers: false)
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("PageOneNativeText");
                col.Item().PageBreak();
                col.Item().Image(CreateSolidPng(4, 4), 120.0, 60.0);
            }))
            .ToBytes();
        var engine = Substitute.For<IPdfOcrEngine>();
        engine.RecognizePageAsync(Arg.Any<PdfOcrPageInput>(), Arg.Any<CancellationToken>())
            .Returns(new PdfOcrPageResult(2, [new PdfOcrWord("PageTwoScannedOcr", 0.1, 0.1, 0.4, 0.05, 0.95)]));

        // Act
        PdfOcrTextExtractionResult extracted = await MorionDocument.ExtractPdfTextWithOcrAsync(mixedPdf, engine);

        // Assert
        Assert.AreEqual(2, extracted.Pages.Count);
        Assert.IsFalse(extracted.Pages[0].UsedOcr);
        StringAssert.Contains(extracted.Pages[0].Text, "PageOneNativeText");
        Assert.IsTrue(extracted.Pages[1].UsedOcr);
        Assert.AreEqual("PageTwoScannedOcr", extracted.Pages[1].Text);
        StringAssert.Contains(extracted.FullText, "PageTwoScannedOcr");
    }

    /// <summary>驗證 MakePdfSearchableToFileAsync 可將可搜尋雙層 PDF 輸出至磁碟並能再次開啟擷取文字。</summary>
    [TestMethod]
    public async Task Given_ScannedPdf_When_MakePdfSearchableToFileAsync_Then_WritesValidSearchablePdfFile()
    {
        // Arrange
        byte[] scanPdf = MorionDocument.CreatePdf()
            .WithAutoSystemFontEmbedding(false)
            .WithFooter(string.Empty, includePageNumbers: false)
            .Compose(c => c.Image(CreateSolidPng(4, 4), 100.0, 50.0))
            .ToBytes();
        var engine = Substitute.For<IPdfOcrEngine>();
        engine.RecognizePageAsync(Arg.Any<PdfOcrPageInput>(), Arg.Any<CancellationToken>())
            .Returns(new PdfOcrPageResult(1, [new PdfOcrWord("FILE-OCR-READY", 0.1, 0.1, 0.4, 0.05, 0.99)]));
        string outPath = Path.Combine(Path.GetTempPath(), $"morion-ocr-{Guid.NewGuid():N}.pdf");

        try
        {
            // Act
            await MorionDocument.MakePdfSearchableToFileAsync(scanPdf, outPath, engine);
            byte[] fileBytes = await File.ReadAllBytesAsync(outPath);

            // Assert
            using PdfReaderDocument doc = PdfReaderDocument.Open(fileBytes);
            StringAssert.Contains(doc.GetPage(1).ExtractText(), "FILE-OCR-READY");
        }
        finally
        {
            if (File.Exists(outPath)) File.Delete(outPath);
        }
    }

    /// <summary>驗證陣列封包形式之 XFA PDF 可正確識別為 Static 並合併解析 template 與 datasets 欄位。</summary>
    [TestMethod]
    public void Given_XfaPacketArrayPdf_When_InspectPdfXfa_Then_ParsesPacketsFieldsAndValues()
    {
        // Arrange
        const string templateXml = """
            <template xmlns="http://www.xfa.org/schema/xfa-template/3.3/">
              <subform name="form1" layout="position">
                <field name="ApplicantName" x="10mm" y="20mm" w="80mm" h="8mm"><ui><textEdit/></ui></field>
                <field name="ApproveFlag"><ui><checkButton/></ui></field>
              </subform>
            </template>
            """;
        const string datasetsXml = """
            <xfa:datasets xmlns:xfa="http://www.xfa.org/schema/xfa-data/1.0/">
              <xfa:data><form1><ApplicantName>Alice Chen</ApplicantName><ApproveFlag>1</ApproveFlag></form1></xfa:data>
            </xfa:datasets>
            """;
        byte[] xfaPdf = BuildSyntheticXfaPdf(templateXml, datasetsXml, arrayMode: true, dynamicCatalogFlag: false);

        // Act
        PdfXfaDocumentInfo info = MorionDocument.InspectPdfXfa(xfaPdf);

        // Assert
        Assert.IsTrue(info.HasXfa);
        Assert.AreEqual(PdfXfaFormType.Static, info.FormType);
        Assert.AreEqual(2, info.Packets.Count);
        Assert.AreEqual(2, info.Fields.Count);
        Assert.AreEqual("ApplicantName", info.Fields[0].Name);
        Assert.AreEqual("Alice Chen", info.Fields[0].Value);
        Assert.AreEqual("checkButton", info.Fields[1].FieldType);
    }

    /// <summary>驗證單一 XDP 串流且具動態子表單/NeedsRendering 標記之 XFA PDF 會正確識別為 Dynamic。</summary>
    [TestMethod]
    public void Given_DynamicSingleStreamXdpPdf_When_InspectPdfXfa_Then_DetectsDynamicFormType()
    {
        // Arrange
        const string templateXml = """
            <template xmlns="http://www.xfa.org/schema/xfa-template/3.3/">
              <subform name="invoice" layout="tb">
                <occur max="-1" />
                <field name="OrderId"><ui><textEdit/></ui></field>
              </subform>
            </template>
            """;
        const string datasetsXml = """
            <xfa:datasets xmlns:xfa="http://www.xfa.org/schema/xfa-data/1.0/">
              <xfa:data><invoice><OrderId>ORD-2026</OrderId></invoice></xfa:data>
            </xfa:datasets>
            """;
        byte[] xdpPdf = BuildSyntheticXfaPdf(templateXml, datasetsXml, arrayMode: false, dynamicCatalogFlag: true);

        // Act
        PdfXfaDocumentInfo info = MorionDocument.InspectPdfXfa(xdpPdf);

        // Assert
        Assert.IsTrue(info.HasXfa);
        Assert.AreEqual(PdfXfaFormType.Dynamic, info.FormType);
        Assert.AreEqual("ORD-2026", info.Fields[0].Value);
    }

    /// <summary>驗證 FillPdfXfaData 可更新既有欄位與新增缺失節點至 datasets，並透過 InspectPdfXfa 完整來回讀回。</summary>
    [TestMethod]
    public void Given_XfaPdf_When_FillPdfXfaData_Then_UpdatesExistingAndCreatesMissingDatasetNodes()
    {
        // Arrange
        const string templateXml = """
            <template xmlns="http://www.xfa.org/schema/xfa-template/3.3/">
              <subform name="form1">
                <field name="Customer"><ui><textEdit/></ui></field>
                <field name="Department"><ui><textEdit/></ui></field>
              </subform>
            </template>
            """;
        const string datasetsXml = """
            <xfa:datasets xmlns:xfa="http://www.xfa.org/schema/xfa-data/1.0/">
              <xfa:data><form1><Customer>OldCo</Customer></form1></xfa:data>
            </xfa:datasets>
            """;
        byte[] xfaPdf = BuildSyntheticXfaPdf(templateXml, datasetsXml, arrayMode: true, dynamicCatalogFlag: false);

        // Act
        byte[] filledPdf = MorionDocument.FillPdfXfaData(xfaPdf, new Dictionary<string, string>
        {
            ["Customer"] = "MorionTech",
            ["form1.Department"] = "Engineering"
        });
        PdfXfaDocumentInfo updated = MorionDocument.InspectPdfXfa(filledPdf);

        // Assert
        Assert.AreEqual("MorionTech", updated.Fields[0].Value);
        Assert.AreEqual("Engineering", updated.Fields[1].Value);
    }

    /// <summary>驗證 FlattenPdfXfaToStaticPdf 會將 XFA 表單欄位與數值轉成無 /XFA 依存之純靜態可搜尋 PDF。</summary>
    [TestMethod]
    public void Given_FilledXfaPdf_When_FlattenPdfXfaToStaticPdf_Then_ProducesStaticSearchablePdfWithoutXfa()
    {
        // Arrange
        const string templateXml = """
            <template xmlns="http://www.xfa.org/schema/xfa-template/3.3/">
              <subform name="form1">
                <field name="ContractCode"><ui><textEdit/></ui></field>
                <field name="AmountUsd"><ui><numericEdit/></ui></field>
              </subform>
            </template>
            """;
        const string datasetsXml = """
            <xfa:datasets xmlns:xfa="http://www.xfa.org/schema/xfa-data/1.0/">
              <xfa:data><form1><ContractCode>CNT-889</ContractCode><AmountUsd>45000</AmountUsd></form1></xfa:data>
            </xfa:datasets>
            """;
        byte[] xfaPdf = BuildSyntheticXfaPdf(templateXml, datasetsXml, arrayMode: false, dynamicCatalogFlag: true);

        // Act
        byte[] flattened = MorionDocument.FlattenPdfXfaToStaticPdf(xfaPdf, new PdfXfaFlattenOptions
        {
            DocumentTitle = "Contract Archive"
        });
        PdfXfaDocumentInfo flatInfo = MorionDocument.InspectPdfXfa(flattened);

        // Assert
        Assert.IsFalse(flatInfo.HasXfa);
        Assert.AreEqual(PdfXfaFormType.None, flatInfo.FormType);
        using PdfReaderDocument doc = PdfReaderDocument.Open(flattened);
        string text = doc.GetPage(1).ExtractText();
        StringAssert.Contains(text, "CNT-889");
        StringAssert.Contains(text, "45000");
    }

    /// <summary>驗證 XFA XML 若內含惡意 DOCTYPE / XXE 外部實體宣告，會遭安全 XML 解析器拒絕並擲出 XmlException。</summary>
    [TestMethod]
    public void Given_XfaPdfWithMaliciousDtdEntity_When_InspectPdfXfa_Then_ThrowsXmlException()
    {
        // Arrange
        const string xxeXml = """
            <?xml version="1.0"?>
            <!DOCTYPE foo [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>
            <template><subform name="f"><field name="k"/></subform></template>
            """;
        const string datasetsXml = "<xfa:datasets xmlns:xfa=\"http://www.xfa.org/schema/xfa-data/1.0/\"><xfa:data/></xfa:datasets>";
        byte[] maliciousPdf = BuildSyntheticXfaPdf(xxeXml, datasetsXml, arrayMode: true, dynamicCatalogFlag: false);

        // Act & Assert
        Assert.ThrowsException<XmlException>(() => MorionDocument.InspectPdfXfa(maliciousPdf));
    }

    private static byte[] CreateSolidPng(int width, int height)
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        byte[] ihdr = new byte[13];
        ihdr[0] = (byte)(width >> 24); ihdr[1] = (byte)(width >> 16); ihdr[2] = (byte)(width >> 8); ihdr[3] = (byte)width;
        ihdr[4] = (byte)(height >> 24); ihdr[5] = (byte)(height >> 16); ihdr[6] = (byte)(height >> 8); ihdr[7] = (byte)height;
        ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
        WritePngChunk(ms, "IHDR", ihdr);

        byte[] raw = new byte[height * (1 + width * 3)];
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * (1 + width * 3);
            raw[rowStart] = 0;
            for (int x = 0; x < width; x++)
            {
                int px = rowStart + 1 + x * 3;
                raw[px] = 240; raw[px + 1] = 240; raw[px + 2] = 240;
            }
        }
        using var zMs = new MemoryStream();
        using (var zlib = new ZLibStream(zMs, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw);
        WritePngChunk(ms, "IDAT", zMs.ToArray());
        WritePngChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream s, string type, byte[] data)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(lenBuf, (uint)data.Length);
        s.Write(lenBuf);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(lenBuf, crc ^ 0xFFFFFFFFu);
        s.Write(lenBuf);
    }

    private static uint UpdateCrc(uint crc, byte[] buf)
    {
        foreach (byte b in buf)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc;
    }

    private static byte[] BuildSyntheticXfaPdf(
        string templateXml,
        string datasetsXml,
        bool arrayMode,
        bool dynamicCatalogFlag)
    {
        var objects = new SortedDictionary<int, byte[]>();
        string needsRendering = dynamicCatalogFlag ? " /NeedsRendering true" : string.Empty;
        objects[1] = Encoding.ASCII.GetBytes($"<< /Type /Catalog /Pages 2 0 R /AcroForm 4 0 R{needsRendering} >>");
        objects[2] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [ 3 0 R ] /Count 1 >>");
        objects[3] = Encoding.ASCII.GetBytes("<< /Type /Page /Parent 2 0 R /MediaBox [ 0 0 595 842 ] /Resources << >> >>");

        if (arrayMode)
        {
            objects[4] = Encoding.ASCII.GetBytes("<< /Fields [] /XFA [ (template) 5 0 R (datasets) 6 0 R ] >>");
            byte[] tBytes = PdfWriterEngine.CompressZlib(Encoding.UTF8.GetBytes(templateXml));
            objects[5] = PdfWriterEngine.BuildStreamObject($"<< /Filter /FlateDecode /Length {tBytes.Length} >>", tBytes);
            byte[] dBytes = PdfWriterEngine.CompressZlib(Encoding.UTF8.GetBytes(datasetsXml));
            objects[6] = PdfWriterEngine.BuildStreamObject($"<< /Filter /FlateDecode /Length {dBytes.Length} >>", dBytes);
        }
        else
        {
            objects[4] = Encoding.ASCII.GetBytes("<< /Fields [] /XFA 5 0 R >>");
            string xdp = $"<xdp:xdp xmlns:xdp=\"http://ns.adobe.com/xdp/\">{templateXml}{datasetsXml}</xdp:xdp>";
            byte[] xdpBytes = PdfWriterEngine.CompressZlib(Encoding.UTF8.GetBytes(xdp));
            objects[5] = PdfWriterEngine.BuildStreamObject($"<< /Filter /FlateDecode /Length {xdpBytes.Length} >>", xdpBytes);
        }

        using var ms = new MemoryStream();
        ms.Write("%PDF-1.7\n%\xE2\xE3\xCF\xD3\n"u8);
        var offsets = new Dictionary<int, long>();
        foreach (KeyValuePair<int, byte[]> kvp in objects)
        {
            offsets[kvp.Key] = ms.Position;
            ms.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{kvp.Key} 0 obj\n")));
            ms.Write(kvp.Value);
            ms.Write("\nendobj\n"u8);
        }

        long xrefPos = ms.Position;
        int maxId = objects.Count;
        ms.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"xref\n0 {maxId + 1}\n0000000000 65535 f \n")));
        for (int id = 1; id <= maxId; id++)
            ms.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{offsets[id]:D10} 00000 n \n")));
        ms.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"trailer\n<< /Size {maxId + 1} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n")));
        return ms.ToArray();
    }
}
