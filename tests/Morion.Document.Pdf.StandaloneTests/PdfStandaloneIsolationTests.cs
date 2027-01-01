using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Export;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Layout;
using Morion.Document.Styling;

namespace Morion.Document.Pdf.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Pdf</c> 在無 OOXML 與無 umbrella 套件相依下的獨立建置、執行期隔離與 <see cref="MorionPdf"/> 門面功能。
/// </summary>
[TestClass]
public sealed class PdfStandaloneIsolationTests
{
    private static readonly string[] ForbiddenAssemblies =
    [
        "Morion.Document",
        "Morion.Document.OoxmlCommon",
        "Morion.Document.Wordprocessing",
        "Morion.Document.Presentation",
        "Morion.Document.Spreadsheet"
    ];

    /// <summary>
    /// 驗證獨立參考 <c>Morion.Document.Pdf</c> 時，使用 <see cref="MorionPdf.Create"/>、
    /// <see cref="PdfTableBuilder"/> 與 <see cref="PdfLayoutContainer.FlowTable(Action{PdfTableBuilder})"/> 可完整產生並回讀 PDF。
    /// </summary>
    [TestMethod]
    public void Given_StandalonePdfBuilder_When_GeneratingAndReadingFlowTablePdf_Then_ReturnsValidPdfAndExtractsText()
    {
        // Arrange
        var builder = MorionPdf.Create()
            .WithTheme(OoxmlThemePresets.FluentLight)
            .AddHeading("Standalone PDF Report", 1)
            .AddParagraph("Pure PDF engine without OOXML.")
            .AddFlowTable(table => table
                .Style(WordTablePreset.FluentCard)
                .AddHeaderRow("Metric", "Value")
                .AddRow("Latency", "12ms"))
            .Compose(root => root.Column(col =>
            {
                col.Item().Text("Composed section").Bold();
                col.Item().FlowTable(t => t
                    .AddHeaderRow("Item", "Status")
                    .AddRow("Isolation", "Verified"));
            }));

        // Act
        byte[] pdfBytes = builder.ToBytes();
        string extracted = MorionPdf.ExtractText(pdfBytes);

        // Assert
        Assert.IsTrue(pdfBytes.Length > 100);
        StringAssert.StartsWith(Encoding.ASCII.GetString(pdfBytes, 0, 5), "%PDF-");
        StringAssert.Contains(extracted, "Standalone PDF Report");
        StringAssert.Contains(extracted, "Pure PDF engine without OOXML.");
        StringAssert.Contains(extracted, "Latency");
        StringAssert.Contains(extracted, "12ms");
        StringAssert.Contains(extracted, "Composed section");
        StringAssert.Contains(extracted, "Verified");
    }

    /// <summary>
    /// 驗證 <see cref="MorionPdf.Merge(ReadOnlySpan{byte[]})"/> 可在無 OOXML 參考下合併多份 PDF。
    /// </summary>
    [TestMethod]
    public void Given_TwoStandalonePdfs_When_CallingMorionPdfMerge_Then_CombinesPagesAndText()
    {
        // Arrange
        byte[] first = MorionPdf.Create().AddParagraph("FirstDocumentToken").ToBytes();
        byte[] second = MorionPdf.Create().AddParagraph("SecondDocumentToken").ToBytes();

        // Act
        byte[] merged = MorionPdf.Merge(first, second);
        using PdfReaderDocument reader = MorionPdf.Open(merged);
        string text = reader.ExtractAllText();

        // Assert
        Assert.AreEqual(2, reader.PageCount);
        StringAssert.Contains(text, "FirstDocumentToken");
        StringAssert.Contains(text, "SecondDocumentToken");
    }

    /// <summary>
    /// 驗證 <see cref="MorionPdf.ApplyRedactions(byte[], System.Collections.Generic.IReadOnlyList{PdfRedactionBox}, PdfRedactionOptions?)"/>
    /// 會實體移除遮蔽區域文字，確保機密字串零殘留。
    /// </summary>
    [TestMethod]
    public void Given_PdfWithSecretText_When_CallingMorionPdfApplyRedactions_Then_SecretIsAbsentFromExtractedText()
    {
        // Arrange
        const string secret = "TOP_SECRET_TOKEN_98765";
        byte[] source = MorionPdf.Create()
            .AddPage(PdfPageSize.A4Portrait, page =>
            {
                page.AddPositionedText(72.0, 100.0, 300.0, 24.0, secret, 12.0);
                page.AddPositionedText(72.0, 200.0, 300.0, 24.0, "PUBLIC_TEXT_KEEP", 12.0);
            })
            .ToBytes();
        var box = new PdfRedactionBox(
            PageNumber: 1,
            NormalizedLeft: 0.05,
            NormalizedTop: 0.08,
            NormalizedWidth: 0.70,
            NormalizedHeight: 0.08);

        // Act
        byte[] redacted = MorionPdf.ApplyRedactions(source, [box]);
        string extracted = MorionPdf.ExtractText(redacted);

        // Assert
        Assert.IsFalse(extracted.Contains(secret, StringComparison.Ordinal), "Redacted secret leaked into extracted text.");
        StringAssert.Contains(extracted, "PUBLIC_TEXT_KEEP");
    }

    /// <summary>
    /// 驗證 <see cref="MorionPdf.ConvertHtmlToPdf(string, Pdf.Html.HtmlToPdfOptions?)"/>、
    /// <see cref="MorionPdf.AuditConformance(byte[], PdfConformanceProfile)"/> 與
    /// <see cref="MorionPdf.ConvertToCSharp(byte[], DocumentCSharpExportOptions?)"/> 皆可獨立運作。
    /// </summary>
    [TestMethod]
    public void Given_HtmlInput_When_CallingMorionPdfHtmlAuditAndCSharp_Then_AllSucceedStandalone()
    {
        // Arrange
        const string html = "<html><body><h1>Standalone HTML</h1><p>Hello Pure PDF</p></body></html>";

        // Act
        byte[] pdfBytes = MorionPdf.ConvertHtmlToPdf(html);
        PdfConformanceAuditReport report = MorionPdf.AuditConformance(pdfBytes, PdfConformanceProfile.PdfA2b);
        DocumentCSharpExportResult csharp = MorionPdf.ConvertToCSharp(pdfBytes);

        // Assert
        StringAssert.Contains(MorionPdf.ExtractText(pdfBytes), "Standalone HTML");
        Assert.IsNotNull(report);
        Assert.IsFalse(string.IsNullOrWhiteSpace(csharp.Code));
    }

    /// <summary>
    /// 驗證獨立 PDF 套件可透過 JSON 檔案載入 <see cref="OoxmlTheme"/> 並套用至文件。
    /// </summary>
    [TestMethod]
    public void Given_JsonThemeFile_When_CallingWithTheme_Then_LoadsThemeWithoutOoxmlCodec()
    {
        // Arrange
        string tempPath = Path.Combine(Path.GetTempPath(), $"morion-pdf-theme-{Guid.NewGuid():N}.json");
        File.WriteAllText(tempPath, OoxmlThemePresets.FluentLight.ToJson(), Encoding.UTF8);

        try
        {
            // Act
            byte[] pdfBytes = MorionPdf.Create()
                .WithTheme(tempPath)
                .AddParagraph("Themed JSON paragraph")
                .ToBytes();

            // Assert
            StringAssert.StartsWith(Encoding.ASCII.GetString(pdfBytes, 0, 5), "%PDF-");
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    /// <summary>
    /// 驗證未載入 <c>OoxmlCommon</c> 時，傳入非 JSON 主題檔會拋出具引導訊息的 <see cref="NotSupportedException"/>。
    /// </summary>
    [TestMethod]
    public void Given_NonJsonThemeFileWithoutOoxmlCommon_When_CallingWithTheme_Then_ThrowsActionableNotSupportedException()
    {
        // Arrange
        string tempPath = Path.Combine(Path.GetTempPath(), $"morion-pdf-theme-{Guid.NewGuid():N}.thmx");
        File.WriteAllBytes(tempPath, [0x50, 0x4B, 0x03, 0x04]);

        try
        {
            // Act
            var ex = Assert.ThrowsException<NotSupportedException>(() => MorionPdf.Create().WithTheme(tempPath));

            // Assert
            StringAssert.Contains(ex.Message, "Morion.Document.OoxmlCommon");
            StringAssert.Contains(ex.Message, "EnsureRegistered");
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    /// <summary>
    /// 驗證 <c>Morion.Document.Pdf</c> 的靜態參考與執行期已載入組件皆不含 umbrella 或 OOXML 套件。
    /// </summary>
    [TestMethod]
    public void Given_StandalonePdfProcess_When_InspectingAssemblies_Then_NoOoxmlOrUmbrellaLoadedOrReferenced()
    {
        // Arrange
        Assembly pdfAssembly = typeof(MorionPdf).Assembly;

        // Act
        string[] referencedNames = pdfAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToArray();
        string[] loadedNames = AppDomain.CurrentDomain.GetAssemblies()
            .Select(a => a.GetName().Name ?? string.Empty)
            .ToArray();

        // Assert
        foreach (string forbidden in ForbiddenAssemblies)
        {
            Assert.IsFalse(referencedNames.Contains(forbidden, StringComparer.OrdinalIgnoreCase), $"Unexpected reference: {forbidden}");
            Assert.IsFalse(loadedNames.Contains(forbidden, StringComparer.OrdinalIgnoreCase), $"Unexpected loaded assembly: {forbidden}");
        }
    }
}
