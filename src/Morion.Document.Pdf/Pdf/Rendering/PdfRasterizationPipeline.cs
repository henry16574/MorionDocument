using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Morion.Document.Pdf.Rendering;

/// <summary>
/// 協調 PDF 頁面場景抽取與可插拔 <see cref="IPdfPageRasterizer"/> 渲染與檔案輸出管線。
/// </summary>
public static class PdfRasterizationPipeline
{
    /// <summary>自 PDF 位元組抽取指定（或全部）1-based 頁面的視覺渲染場景清單。</summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="pageNumbers1Based">選用之 1-based 目標頁碼集合；<see langword="null"/> 表示全頁。</param>
    /// <param name="readOptions">選用之 PDF 讀取選項。</param>
    /// <returns>對應頁面的 <see cref="PdfPageRenderScene"/> 清單。</returns>
    public static IReadOnlyList<PdfPageRenderScene> ExtractScenes(
        byte[] pdfBytes,
        IEnumerable<int>? pageNumbers1Based = null,
        PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        return ExtractScenes(doc, pageNumbers1Based);
    }

    /// <summary>自已開啟的 <see cref="PdfReaderDocument"/> 抽取指定（或全部）1-based 頁面的視覺渲染場景清單。</summary>
    /// <param name="doc">已開啟的 PDF 讀取文件。</param>
    /// <param name="pageNumbers1Based">選用之 1-based 目標頁碼集合；<see langword="null"/> 表示全頁。</param>
    /// <returns>對應頁面的 <see cref="PdfPageRenderScene"/> 清單。</returns>
    public static IReadOnlyList<PdfPageRenderScene> ExtractScenes(
        PdfReaderDocument doc,
        IEnumerable<int>? pageNumbers1Based = null)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.PageCount == 0)
            return [];

        List<int> pages = ResolvePages(pageNumbers1Based, doc.PageCount);
        var scenes = new List<PdfPageRenderScene>(pages.Count);
        for (int i = 0; i < pages.Count; i++)
        {
            PdfReaderPage page = doc.GetPage(pages[i]);
            PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, page, includeVisualLines: false);
            scenes.Add(PdfPageScenePainter.ToRenderScene(layout));
        }

        return scenes;
    }

    /// <summary>使用指定 <see cref="IPdfPageRasterizer"/> 將 PDF 頁面非同步光柵化為目標格式影像集合。</summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="rasterizer">頁面光柵化引擎。</param>
    /// <param name="options">選用之光柵化參數選項。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>各目標頁面的光柵化影像清單。</returns>
    public static async Task<IReadOnlyList<PdfRasterizedPage>> RasterizePagesAsync(
        byte[] pdfBytes,
        IPdfPageRasterizer rasterizer,
        PdfRasterizationOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(rasterizer);

        PdfRasterizationOptions opts = options ?? new PdfRasterizationOptions();
        // 先行驗證參數避免在無效設定下開檔或部分運算
        _ = opts.ComputeTargetPixelSize(595.0, 842.0);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, opts.ReadOptions);
        if (doc.PageCount == 0)
            return [];

        List<int> pages = ResolvePages(opts.PageNumbers, doc.PageCount);
        var results = new List<PdfRasterizedPage>(pages.Count);
        ReadOnlyMemory<byte> sourceMem = pdfBytes;

        for (int i = 0; i < pages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            PdfReaderPage page = doc.GetPage(pages[i]);
            PdfPageLayout layout = PdfPageLayoutExtractor.Extract(doc, page, includeVisualLines: false);
            PdfPageRenderScene scene = PdfPageScenePainter.ToRenderScene(layout);
            string? svg = opts.IncludeSvgMarkup ? PdfSvgPageExporter.BuildPageSvg(layout) : null;

            var input = new PdfPageRenderInput(page.PageNumber, doc.PageCount, scene, sourceMem, svg);
            PdfRasterizedPage rendered = await rasterizer.RasterizePageAsync(input, opts, ct).ConfigureAwait(false);
            results.Add(rendered);
        }

        return results;
    }

    /// <summary>使用指定 <see cref="IPdfPageRasterizer"/> 將單一 1-based PDF 頁面非同步光柵化為影像。</summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="pageNumber1Based">目標 1-based 頁碼。</param>
    /// <param name="rasterizer">頁面光柵化引擎。</param>
    /// <param name="options">選用之光柵化參數選項。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>單頁光柵化影像結果。</returns>
    public static async Task<PdfRasterizedPage> RasterizePageAsync(
        byte[] pdfBytes,
        int pageNumber1Based,
        IPdfPageRasterizer rasterizer,
        PdfRasterizationOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageNumber1Based, 1);
        PdfRasterizationOptions baseOpts = options ?? new PdfRasterizationOptions();
        var singleOpts = new PdfRasterizationOptions
        {
            Dpi = baseOpts.Dpi,
            Format = baseOpts.Format,
            Quality = baseOpts.Quality,
            BackgroundColorHex = baseOpts.BackgroundColorHex,
            MaxWidthPx = baseOpts.MaxWidthPx,
            MaxHeightPx = baseOpts.MaxHeightPx,
            IncludeSvgMarkup = baseOpts.IncludeSvgMarkup,
            PageNumbers = [pageNumber1Based],
            ReadOptions = baseOpts.ReadOptions
        };

        IReadOnlyList<PdfRasterizedPage> pages =
            await RasterizePagesAsync(pdfBytes, rasterizer, singleOpts, ct).ConfigureAwait(false);
        return pages.Count > 0
            ? pages[0]
            : throw new ArgumentOutOfRangeException(nameof(pageNumber1Based), pageNumber1Based, "Requested PDF page does not exist.");
    }

    /// <summary>使用指定 <see cref="IPdfPageRasterizer"/> 將 PDF 頁面非同步光柵化並寫入目標目錄。</summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="outputDirectory">輸出影像目錄路徑。</param>
    /// <param name="rasterizer">頁面光柵化引擎。</param>
    /// <param name="options">選用之光柵化參數選項。</param>
    /// <param name="fileNamePrefix">輸出檔案名稱前綴。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>已寫入之影像檔案完整路徑清單。</returns>
    public static async Task<IReadOnlyList<string>> SavePagesAsImagesAsync(
        byte[] pdfBytes,
        string outputDirectory,
        IPdfPageRasterizer rasterizer,
        PdfRasterizationOptions? options = null,
        string fileNamePrefix = "page",
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileNamePrefix);

        IReadOnlyList<PdfRasterizedPage> renderedPages =
            await RasterizePagesAsync(pdfBytes, rasterizer, options, ct).ConfigureAwait(false);

        string fullDir = Path.GetFullPath(outputDirectory);
        string safePrefix = ValidateFileNamePrefix(fileNamePrefix);
        Directory.CreateDirectory(fullDir);
        string dirWithSep = fullDir.EndsWith(Path.DirectorySeparatorChar)
            ? fullDir
            : fullDir + Path.DirectorySeparatorChar;

        var paths = new List<string>(renderedPages.Count);
        for (int i = 0; i < renderedPages.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            PdfRasterizedPage page = renderedPages[i];
            string ext = GetFileExtension(page.Format);
            string filePath = Path.GetFullPath(Path.Combine(
                fullDir,
                string.Create(CultureInfo.InvariantCulture, $"{safePrefix}-{page.PageNumber}.{ext}")));
            if (!filePath.StartsWith(dirWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("File name prefix resolves outside the target output directory.", nameof(fileNamePrefix));
            }

            await File.WriteAllBytesAsync(filePath, page.ImageBytes, ct).ConfigureAwait(false);
            paths.Add(filePath);
        }

        return paths;
    }

    private static string ValidateFileNamePrefix(string fileNamePrefix)
    {
        string safe = fileNamePrefix.Trim();
        if (safe.Length == 0 ||
            safe.Contains("..", StringComparison.Ordinal) ||
            safe.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            safe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("File name prefix contains invalid path characters.", nameof(fileNamePrefix));
        }

        return safe;
    }

    private static string GetFileExtension(PdfRasterImageFormat format) => format switch
    {
        PdfRasterImageFormat.Jpeg => "jpg",
        PdfRasterImageFormat.Webp => "webp",
        PdfRasterImageFormat.RawRgba32 => "rgba",
        _ => "png"
    };

    private static List<int> ResolvePages(IEnumerable<int>? pageNumbers1Based, int pageCount)
    {
        if (pageNumbers1Based is null)
        {
            var all = new List<int>(pageCount);
            for (int i = 1; i <= pageCount; i++) all.Add(i);
            return all;
        }

        var selected = new List<int>();
        foreach (int p in pageNumbers1Based)
        {
            if (p < 1 || p > pageCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(pageNumbers1Based), p,
                    string.Create(CultureInfo.InvariantCulture, $"Page {p} is outside valid range 1..{pageCount}."));
            }
            selected.Add(p);
        }

        return selected;
    }
}
