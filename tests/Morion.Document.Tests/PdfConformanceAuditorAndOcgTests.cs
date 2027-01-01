using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Pdf;

namespace Morion.Document.Tests;

/// <summary>
/// 驗證 PDF/A-2b..3a 與 PDF/UA-1 合規稽核器及 OCG 可選內容圖層讀寫功能。
/// </summary>
[TestClass]
public sealed class PdfConformanceAuditorAndOcgTests
{
    /// <summary>
    /// 測試符合 PDF/A-2b 規範的文件經合規稽核後應回報零錯誤與完整 XMP/OutputIntent（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_PdfA2bDocument_When_AuditPdfConformance_Then_ReportsCompliant()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Archive Invoice").Author("Morion"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA2b)
            .Compose(c => c.Text("Deterministic archival body text"))
            .ToBytes();

        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA2b);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join("; ", report.Findings));
        Assert.AreEqual(0, report.ErrorCount);
        Assert.IsTrue(report.HasXmpMetadata);
        Assert.IsTrue(report.HasOutputIntent);
        Assert.IsFalse(report.HasNonEmbeddedFonts);
    }

    /// <summary>
    /// 測試含結構樹與語系標記的 PDF/UA-1 無障礙文件經稽核後應回報合規（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_PdfUa1Document_When_AuditPdfConformance_Then_ReportsCompliant()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Accessible Handbook").Author("Morion"))
            .WithPdfUaConformance("zh-TW")
            .Compose(c => c.Column(col =>
            {
                col.Item().SemanticHeading(1).Text("Accessible Section");
                col.Item().SemanticParagraph().Text("Body paragraph mapped to structure tree.");
            }))
            .ToBytes();

        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfUa1);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join("; ", report.Findings));
        Assert.IsTrue(report.HasStructTreeRoot);
        Assert.IsTrue(report.HasMarkInfoMarked);
        Assert.IsTrue(report.HasLang);
        Assert.IsTrue(report.DisplayDocTitle);
    }

    /// <summary>
    /// 測試未標記結構樹的一般文件以 PDF/UA-1 稽核時應回報結構與中繼資料錯誤（反面測試）。
    /// </summary>
    [TestMethod]
    public void Given_PlainUntaggedDocument_When_AuditedAgainstPdfUa1_Then_ReportsStructureAndMetadataErrors()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .AddParagraph("Plain untagged document")
            .ToBytes();

        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfUa1);

        // Assert
        Assert.IsFalse(report.IsCompliant);
        Assert.IsTrue(report.ErrorCount >= 3);
        Assert.IsFalse(report.HasStructTreeRoot);
        Assert.IsFalse(report.HasLang);
    }

    /// <summary>
    /// 測試啟用快速網頁檢視線性化的 PDF/A-3b 文件經稽核後應偵測到 IsLinearized 旗標（正面測試）。
    /// </summary>
    [TestMethod]
    public void Given_LinearizedPdfA3bDocument_When_AuditPdfConformance_Then_DetectsLinearizedFlag()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .WithMetadata(m => m.Title("Linearized Archive"))
            .WithPdfAConformance(PdfAConformanceLevel.PdfA3b)
            .WithLinearization(true)
            .Compose(c => c.Text("Fast Web View enabled"))
            .ToBytes();

        // Act
        PdfConformanceAuditReport report = MorionDocument.AuditPdfConformance(pdf, PdfConformanceProfile.PdfA3b);

        // Assert
        Assert.IsTrue(report.IsCompliant, string.Join("; ", report.Findings));
        Assert.IsTrue(report.IsLinearized);
    }

    /// <summary>
    /// 測試定義 OCG 可選內容圖層後寫入、讀取與切換顯示狀態應完整往返保留（正面測試）。
    /// </summary>
    [TestMethod]
    public async Task Given_DefinedOptionalContentLayers_When_WrittenReadAndToggled_Then_RoundTripsCleanly()
    {
        // Arrange
        byte[] pdf = MorionDocument.CreatePdf()
            .DefineLayer("guides", "Designer Guides", visibleByDefault: true)
            .DefineLayer("draft", "Watermark Draft", visibleByDefault: false, printable: false)
            .Compose(c => c.Column(col =>
            {
                col.Item().OptionalLayer("guides").Text("Grid guide overlay");
                col.Item().OptionalLayer("draft").Text("DRAFT STAMP");
                col.Item().Text("Base content always visible");
            }))
            .ToBytes();
        string tempDir = Path.Combine(Path.GetTempPath(), "MorionDoc_OcgAsyncTests");
        Directory.CreateDirectory(tempDir);
        string srcPath = Path.Combine(tempDir, "in.pdf");
        string outPath = Path.Combine(tempDir, "out.pdf");

        try
        {
            // Act
            IReadOnlyList<PdfOptionalLayerInfo> layers = MorionDocument.ReadPdfOptionalLayers(pdf);
            byte[] updated = MorionDocument.SetPdfOptionalLayerVisibility(pdf, new Dictionary<string, bool>
            {
                ["Designer Guides"] = false,
                ["Watermark Draft"] = true
            });
            IReadOnlyList<PdfOptionalLayerInfo> reloaded = MorionDocument.ReadPdfOptionalLayers(updated);
            await File.WriteAllBytesAsync(srcPath, pdf);
            PdfConformanceAuditReport asyncAudit = await MorionDocument.AuditPdfConformanceAsync(srcPath, PdfConformanceProfile.PdfA2b);
            IReadOnlyList<PdfOptionalLayerInfo> asyncLayers = await MorionDocument.ReadPdfOptionalLayersAsync(srcPath);
            await MorionDocument.SetPdfOptionalLayerVisibilityAsync(
                srcPath, outPath, new Dictionary<string, bool> { ["Watermark Draft"] = true });
            IReadOnlyList<PdfOptionalLayerInfo> asyncAfter = await MorionDocument.ReadPdfOptionalLayersAsync(outPath);

            // Assert
            using (PdfReaderDocument doc = PdfReaderDocument.Open(pdf))
            {
                Assert.IsTrue(doc.Catalog?.ContainsKey("OCProperties") == true);
                PdfReaderPage page = doc.GetPage(1);
                Assert.IsTrue(page.PageDict.TryGet("Contents", out PdfObject? rawContents));
                string contentOps = Encoding.Latin1.GetString(doc.GetStreamBytes(doc.ResolveStream(rawContents)!));
                Assert.IsTrue(contentOps.Contains("/OC /OC1 BDC", System.StringComparison.Ordinal));
                Assert.IsTrue(contentOps.Contains("/OC /OC2 BDC", System.StringComparison.Ordinal));
                Assert.IsTrue(contentOps.Contains("EMC", System.StringComparison.Ordinal));
            }

            Assert.AreEqual(2, layers.Count);
            Assert.AreEqual("Designer Guides", layers[0].Name);
            Assert.IsTrue(layers[0].IsVisibleByDefault);
            Assert.AreEqual("Watermark Draft", layers[1].Name);
            Assert.IsFalse(layers[1].IsVisibleByDefault);
            Assert.AreEqual(2, reloaded.Count);
            Assert.IsFalse(reloaded[0].IsVisibleByDefault);
            Assert.IsTrue(reloaded[1].IsVisibleByDefault);
            Assert.IsFalse(asyncAudit.IsCompliant);
            Assert.AreEqual(2, asyncLayers.Count);
            Assert.IsTrue(asyncAfter[1].IsVisibleByDefault);
        }
        finally
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true);
        }
    }
}
