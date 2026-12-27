using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document;

public static partial class MorionDocument
{
    /// <summary>抽取 PDF 各頁完整的由上而下視覺場景描述 (<see cref="PdfPageRenderScene"/>)。</summary>
    public static IReadOnlyList<PdfPageRenderScene> ExtractPdfPageRenderScenes(
        byte[] pdfBytes, IEnumerable<int>? pageNumbers1Based = null, PdfReadOptions? readOptions = null) =>
        MorionPdf.ExtractPageRenderScenes(pdfBytes, pageNumbers1Based, readOptions);

    /// <summary>透過可插拔 <see cref="IPdfPageRasterizer"/> 將 PDF 頁面非同步光柵化為目標格式影像集合。</summary>
    public static Task<IReadOnlyList<PdfRasterizedPage>> RasterizePdfPagesAsync(
        byte[] pdfBytes, IPdfPageRasterizer rasterizer, PdfRasterizationOptions? options = null, CancellationToken ct = default) =>
        MorionPdf.RasterizePagesAsync(pdfBytes, rasterizer, options, ct);

    /// <summary>透過可插拔 <see cref="IPdfPageRasterizer"/> 將單一 1-based PDF 頁面非同步光柵化為影像。</summary>
    public static Task<PdfRasterizedPage> RasterizePdfPageAsync(
        byte[] pdfBytes, int pageNumber1Based, IPdfPageRasterizer rasterizer, PdfRasterizationOptions? options = null, CancellationToken ct = default) =>
        MorionPdf.RasterizePageAsync(pdfBytes, pageNumber1Based, rasterizer, options, ct);

    /// <summary>透過可插拔 <see cref="IPdfPageRasterizer"/> 將 PDF 頁面光柵化並依序輸出為影像檔至目標目錄。</summary>
    public static Task<IReadOnlyList<string>> SavePdfPagesAsImagesAsync(
        byte[] pdfBytes, string outputDirectory, IPdfPageRasterizer rasterizer, PdfRasterizationOptions? options = null, string fileNamePrefix = "page", CancellationToken ct = default) =>
        MorionPdf.SavePagesAsImagesAsync(pdfBytes, outputDirectory, rasterizer, options, fileNamePrefix, ct);
}
