using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Morion.Document.Graphics;
using Morion.Document.Media;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Graphics.StandaloneTests;

/// <summary>
/// 驗證 <c>Morion.Document.Graphics</c> 在僅參考 <c>Morion.Document.Pdf</c> 與 <c>Morion.Graphics</c>
/// （無 umbrella 與無 OOXML）下的自動註冊、光柵化、像素差異比對與組件隔離。
/// </summary>
[TestClass]
public sealed class GraphicsStandaloneIsolationTests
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
    /// 驗證 <c>Morion.Graphics.SourceGen</c> 與 <see cref="MorionDocumentGraphicsBootstrap"/>
    /// 在執行期自動註冊預設光柵化器、影像編解碼器與 SVG 光柵化器。
    /// </summary>
    [TestMethod]
    public void Given_StandaloneGraphicsHost_When_InspectingBootstrapProviders_Then_DefaultsAreAutoRegistered()
    {
        // Arrange
        IPdfPageRasterizer? rasterizer = null;

        // Act
        rasterizer = MorionDocumentGraphicsBootstrap.PageRasterizer;

        // Assert
        Assert.IsNotNull(rasterizer);
        Assert.IsInstanceOfType<MorionPdfRasterizer>(rasterizer);
        Assert.IsNotNull(DocumentGraphicsRegistry.ImageCodecProvider);
        Assert.IsNotNull(DocumentGraphicsRegistry.ImageEffectProvider);
        Assert.IsNotNull(DocumentGraphicsRegistry.SvgRasterizerProvider);
    }

    /// <summary>
    /// 驗證獨立使用 <see cref="MorionPdf.Create"/> 與 <see cref="PdfGraphics.ToPngAsync"/>
    /// 可產生有效 PNG 位元組。
    /// </summary>
    [TestMethod]
    public async Task Given_StandalonePdfBytes_When_CallingToPngAsync_Then_ProducesValidPng()
    {
        // Arrange
        byte[] pdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("1E40AF").Padding(16).Text(t => t.Span("StandalonePng").Color("FFFFFF").FontSize(16).Bold()))
            .ToBytes();

        // Act
        byte[] png = await PdfGraphics.ToPngAsync(pdf, page: 1, dpi: 96.0);

        // Assert
        Assert.IsTrue(png.Length > 100);
        Assert.AreEqual((byte)0x89, png[0]);
        Assert.AreEqual((byte)'P', png[1]);
        Assert.AreEqual((byte)'N', png[2]);
        Assert.AreEqual((byte)'G', png[3]);
    }

    /// <summary>
    /// 驗證兩份相同 PDF 經 <see cref="PdfGraphics.ComparePagesAsync"/> 比對後變更像素為 0，且相異 PDF 可偵測出差異。
    /// </summary>
    [TestMethod]
    public async Task Given_IdenticalStandalonePdfs_When_CallingComparePagesAsync_Then_ReportsZeroChangedPixels()
    {
        // Arrange
        byte[] pdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("F8FAFC").Padding(16).Text("DeterministicGraphicsCheck"))
            .ToBytes();

        // Act
        PdfImagePixelDiffResult result = await PdfGraphics.ComparePagesAsync(pdf, pdf, page: 1, dpi: 96.0);

        // Assert
        Assert.IsTrue(result.DimensionsMatch);
        Assert.AreEqual(0L, result.ChangedPixels);
        Assert.AreEqual(0.0, result.DiffPercentage, 1e-6);
    }

    /// <summary>
    /// 驗證兩份背景色不同的 PDF 經 <see cref="PdfGraphics.ComparePagesAsync"/> 比對後回報非零差異像素。
    /// </summary>
    [TestMethod]
    public async Task Given_DifferentStandalonePdfs_When_CallingComparePagesAsync_Then_ReportsNonZeroDiff()
    {
        // Arrange
        byte[] leftPdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("FFFFFF").Padding(16).Text("DiffSample"))
            .ToBytes();
        byte[] rightPdf = MorionPdf.Create()
            .WithAutoSystemFontEmbedding(false)
            .Compose(c => c.Background("0F172A").Padding(16).Text(t => t.Span("DiffSample").Color("FFFFFF")))
            .ToBytes();

        // Act
        PdfImagePixelDiffResult result = await PdfGraphics.ComparePagesAsync(leftPdf, rightPdf, page: 1, dpi: 72.0);

        // Assert
        Assert.IsTrue(result.DimensionsMatch);
        Assert.IsTrue(result.ChangedPixels > 0L);
        Assert.IsTrue(result.DiffPercentage > 0.0);
    }

    /// <summary>
    /// 驗證 <c>Morion.Document.Graphics</c> 靜態參考與執行期已載入組件皆不含 umbrella 或任何 OOXML 套件。
    /// </summary>
    [TestMethod]
    public void Given_StandaloneGraphicsProcess_When_InspectingAssemblies_Then_NoOoxmlOrUmbrellaLoadedOrReferenced()
    {
        // Arrange
        Assembly graphicsAssembly = typeof(PdfGraphics).Assembly;

        // Act
        string[] referencedNames = graphicsAssembly.GetReferencedAssemblies()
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
