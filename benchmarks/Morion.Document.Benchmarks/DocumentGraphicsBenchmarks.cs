using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Morion.Document.Graphics;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Benchmarks;

[MemoryDiagnoser]
[ThreadingDiagnoser]
[RankColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class DocumentGraphicsBenchmarks : IDisposable
{
    private readonly SkiaBenchmarkRasterizer _skiaRasterizer = new();
    private PdfPageRenderInput _invoiceRenderInput = null!;
    private PdfPageRenderInput _dashboardRenderInput = null!;

    private PdfRasterizationOptions _opts96Png = null!;
    private PdfRasterizationOptions _opts150Png = null!;
    private PdfRasterizationOptions _opts150Jpeg = null!;
    private PdfRasterizationOptions _opts300Rgba = null!;

    private byte[] _leftRgba150 = [];
    private byte[] _rightRgba150 = [];
    private int _diffWidth;
    private int _diffHeight;
    private bool _disposed;

    [GlobalSetup]
    public void GlobalSetup()
    {
        MorionDocumentGraphicsBootstrap.RegisterIfUnset();

        var pdfBench = new PdfBenchmarks();
        pdfBench.GlobalSetup();
        byte[] invoicePdf = pdfBench.Pdf_Invoice_Morion();
        byte[] dashboardPdf = pdfBench.Pdf_Dashboard_Morion();

        IReadOnlyList<PdfPageRenderScene> invoiceScenes = MorionDocument.ExtractPdfPageRenderScenes(invoicePdf, [1]);
        IReadOnlyList<PdfPageRenderScene> dashboardScenes = MorionDocument.ExtractPdfPageRenderScenes(dashboardPdf, [1]);

        _invoiceRenderInput = new PdfPageRenderInput(1, 1, invoiceScenes[0], invoicePdf);
        _dashboardRenderInput = new PdfPageRenderInput(1, 1, dashboardScenes[0], dashboardPdf);

        _opts96Png = new PdfRasterizationOptions { Dpi = 96.0, Format = PdfRasterImageFormat.Png };
        _opts150Png = new PdfRasterizationOptions { Dpi = 150.0, Format = PdfRasterImageFormat.Png };
        _opts150Jpeg = new PdfRasterizationOptions { Dpi = 150.0, Format = PdfRasterImageFormat.Jpeg, Quality = 90 };
        _opts300Rgba = new PdfRasterizationOptions { Dpi = 300.0, Format = PdfRasterImageFormat.RawRgba32 };

        (byte[] baseRgba, PdfPixelRect bounds) = MorionPdfRasterizer.Default.RenderSceneToRgba(
            invoiceScenes[0],
            new PdfRasterizationOptions { Dpi = 150.0, Format = PdfRasterImageFormat.RawRgba32 });
        _leftRgba150 = baseRgba;
        _diffWidth = bounds.Width;
        _diffHeight = bounds.Height;

        byte[] patchedPdf = MorionDocument.ApplyPdfTextPatches(
            invoicePdf,
            [new PdfTextPatch(1, 0.55, 0.05, 0.35, 0.04, "PAID IN FULL", FontSizePt: 11.0, TextColorHex: "#047857")],
            new PdfTextPatchOptions { AutoDiscoverSystemCjkFont = false });
        IReadOnlyList<PdfPageRenderScene> patchedScenes = MorionDocument.ExtractPdfPageRenderScenes(patchedPdf, [1]);
        (_rightRgba150, _) = MorionPdfRasterizer.Default.RenderSceneToRgba(
            patchedScenes[0],
            new PdfRasterizationOptions { Dpi = 150.0, Format = PdfRasterImageFormat.RawRgba32 });
    }

    // -------------------------------------------------------------------------
    // 1. PDF Page Rasterize — Small (96 DPI PNG)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PdfRasterize_Invoice_96Dpi_Png")]
    [Benchmark(Baseline = true)]
    public async Task<int> Rasterize_Invoice96_SkiaSharp()
    {
        PdfRasterizedPage page = await _skiaRasterizer.RasterizePageAsync(_invoiceRenderInput, _opts96Png).ConfigureAwait(false);
        return page.ImageBytes.Length;
    }

    [BenchmarkCategory("PdfRasterize_Invoice_96Dpi_Png")]
    [Benchmark]
    public async Task<int> Rasterize_Invoice96_MorionGraphics()
    {
        PdfRasterizedPage page = await MorionPdfRasterizer.Default.RasterizePageAsync(_invoiceRenderInput, _opts96Png).ConfigureAwait(false);
        return page.ImageBytes.Length;
    }

    // -------------------------------------------------------------------------
    // 2. PDF Page Rasterize — Medium (150 DPI PNG)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PdfRasterize_Invoice_150Dpi_Png")]
    [Benchmark(Baseline = true)]
    public async Task<int> Rasterize_Invoice150_SkiaSharp()
    {
        PdfRasterizedPage page = await _skiaRasterizer.RasterizePageAsync(_invoiceRenderInput, _opts150Png).ConfigureAwait(false);
        return page.ImageBytes.Length;
    }

    [BenchmarkCategory("PdfRasterize_Invoice_150Dpi_Png")]
    [Benchmark]
    public async Task<int> Rasterize_Invoice150_MorionGraphics()
    {
        PdfRasterizedPage page = await MorionPdfRasterizer.Default.RasterizePageAsync(_invoiceRenderInput, _opts150Png).ConfigureAwait(false);
        return page.ImageBytes.Length;
    }

    // -------------------------------------------------------------------------
    // 3. PDF Page Rasterize — Dashboard 150 DPI JPEG Q90
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PdfRasterize_Dashboard_150Dpi_Jpeg")]
    [Benchmark(Baseline = true)]
    public async Task<int> Rasterize_DashboardJpeg_SkiaSharp()
    {
        PdfRasterizedPage page = await _skiaRasterizer.RasterizePageAsync(_dashboardRenderInput, _opts150Jpeg).ConfigureAwait(false);
        return page.ImageBytes.Length;
    }

    [BenchmarkCategory("PdfRasterize_Dashboard_150Dpi_Jpeg")]
    [Benchmark]
    public async Task<int> Rasterize_DashboardJpeg_MorionGraphics()
    {
        PdfRasterizedPage page = await MorionPdfRasterizer.Default.RasterizePageAsync(_dashboardRenderInput, _opts150Jpeg).ConfigureAwait(false);
        return page.ImageBytes.Length;
    }

    // -------------------------------------------------------------------------
    // 4. PDF Page Rasterize — Large (300 DPI Raw RGBA32)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PdfRasterize_Dashboard_300Dpi_Rgba32")]
    [Benchmark(Baseline = true)]
    public async Task<int> Rasterize_Dashboard300Rgba_SkiaSharp()
    {
        PdfRasterizedPage page = await _skiaRasterizer.RasterizePageAsync(_dashboardRenderInput, _opts300Rgba).ConfigureAwait(false);
        return page.ImageBytes.Length;
    }

    [BenchmarkCategory("PdfRasterize_Dashboard_300Dpi_Rgba32")]
    [Benchmark]
    public async Task<int> Rasterize_Dashboard300Rgba_MorionGraphics()
    {
        PdfRasterizedPage page = await MorionPdfRasterizer.Default.RasterizePageAsync(_dashboardRenderInput, _opts300Rgba).ConfigureAwait(false);
        return page.ImageBytes.Length;
    }

    // -------------------------------------------------------------------------
    // 5. PDF Visual Regression Pixel Diff + Heatmap PNG (150 DPI A4)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PdfPixelDiff_150Dpi_Heatmap")]
    [Benchmark(Baseline = true)]
    public long PixelDiff_150Dpi_SkiaSharp()
    {
        PdfImagePixelDiffResult diff = SkiaBenchmarkRasterizer.ComputePixelDiffSkiaSharp(
            _leftRgba150, _diffWidth, _diffHeight, _rightRgba150, pixelDeltaThreshold: 4, maxHeatmapEdgePx: 1024);
        return diff.ChangedPixels + diff.HeatmapPngBytes.Length;
    }

    [BenchmarkCategory("PdfPixelDiff_150Dpi_Heatmap")]
    [Benchmark]
    public long PixelDiff_150Dpi_MorionGraphics()
    {
        PdfImagePixelDiffResult diff = PdfPixelDiffEngine.ComputeDiff(
            _leftRgba150, _diffWidth, _diffHeight,
            _rightRgba150, _diffWidth, _diffHeight,
            pixelDeltaThreshold: 4, maxHeatmapEdgePx: 1024);
        return diff.ChangedPixels + diff.HeatmapPngBytes.Length;
    }

    [GlobalCleanup]
    public void GlobalCleanup() => Dispose();

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;
        if (disposing)
        {
            _skiaRasterizer.Dispose();
        }
        _disposed = true;
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}
