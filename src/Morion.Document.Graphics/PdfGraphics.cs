using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;
using Morion.Graphics.Imaging;

namespace Morion.Document.Graphics;

/// <summary>
/// 結合 <c>Morion.Document</c> PDF 光柵管線與純託管零 SkiaSharp <c>Morion.Graphics</c> 的精簡高階門面，
/// 提供 PDF 轉 PNG / JPEG / WebP / RGBA32、原子 PNG 寫檔與像素級熱力圖回歸比對能力。
/// </summary>
public static class PdfGraphics
{
    private static readonly SearchValues<char> ForbiddenPrefixChars = SearchValues.Create("/\\:\0");

    /// <summary>釋放光柵化工作區共用池中目前保留的所有離線畫布與緩衝區，供高併發批次結束或記憶體吃緊時即時回收。</summary>
    public static void ReleasePooledWorkspaces() => GraphicsRenderWorkspacePool.TrimAll();

    /// <summary>
    /// 使用 <see cref="MorionPdfRasterizer.Default"/> 將 PDF 頁面非同步光柵化為目標格式影像集合。
    /// </summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="options">光柵化參數選項（<see langword="null"/> 時採用 150 DPI PNG 預設值）。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>各目標頁面的光柵化影像清單。</returns>
    public static Task<IReadOnlyList<PdfRasterizedPage>> RasterizePagesAsync(
        byte[] pdfBytes,
        PdfRasterizationOptions? options = null,
        CancellationToken ct = default) =>
        PdfRasterizationPipeline.RasterizePagesAsync(pdfBytes, MorionDocumentGraphicsBootstrap.PageRasterizer, options, ct);

    /// <summary>
    /// 使用 <see cref="MorionPdfRasterizer.Default"/> 將單一 1-based PDF 頁面非同步光柵化為影像。
    /// </summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="page">目標 1-based 頁碼（預設為 1）。</param>
    /// <param name="options">選用之光柵化參數。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>單頁光柵化影像結果。</returns>
    public static Task<PdfRasterizedPage> RasterizePageAsync(
        byte[] pdfBytes,
        int page = 1,
        PdfRasterizationOptions? options = null,
        CancellationToken ct = default) =>
        PdfRasterizationPipeline.RasterizePageAsync(pdfBytes, page, MorionDocumentGraphicsBootstrap.PageRasterizer, options, ct);

    /// <summary>
    /// 將指定 1-based PDF 頁面快速光柵化並輸出無損 PNG 位元組陣列。
    /// </summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="page">目標 1-based 頁碼（預設為 1）。</param>
    /// <param name="dpi">輸出解析度（DPI，預設 150）。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>PNG 編碼位元組。</returns>
    public static async Task<byte[]> ToPngAsync(
        byte[] pdfBytes,
        int page = 1,
        double dpi = 150.0,
        CancellationToken ct = default)
    {
        PdfRasterizedPage rendered = await RasterizePageAsync(
            pdfBytes,
            page,
            new PdfRasterizationOptions { Dpi = dpi, Format = PdfRasterImageFormat.Png },
            ct).ConfigureAwait(false);
        return rendered.ImageBytes;
    }

    /// <summary>
    /// 將指定 1-based PDF 頁面快速光柵化並輸出 JPEG 位元組陣列。
    /// </summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="page">目標 1-based 頁碼（預設為 1）。</param>
    /// <param name="dpi">輸出解析度（DPI，預設 150）。</param>
    /// <param name="quality">JPEG 品質（1–100，預設 90）。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>JPEG 編碼位元組。</returns>
    public static async Task<byte[]> ToJpegAsync(
        byte[] pdfBytes,
        int page = 1,
        double dpi = 150.0,
        int quality = 90,
        CancellationToken ct = default)
    {
        PdfRasterizedPage rendered = await RasterizePageAsync(
            pdfBytes,
            page,
            new PdfRasterizationOptions { Dpi = dpi, Format = PdfRasterImageFormat.Jpeg, Quality = quality },
            ct).ConfigureAwait(false);
        return rendered.ImageBytes;
    }

    /// <summary>
    /// 將 PDF 頁面光柵化並輸出至目標目錄（當格式為 PNG 時透過 <see cref="PdfAtomicPngWriter.SaveRgbaToPngFile"/> 原子寫檔）。
    /// </summary>
    /// <param name="pdfBytes">來源 PDF 位元組。</param>
    /// <param name="outputDirectory">輸出影像目錄路徑。</param>
    /// <param name="options">光柵化參數選項。</param>
    /// <param name="fileNamePrefix">輸出檔案名稱前綴（預設 <c>"page"</c>）。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>已寫入之影像檔案完整路徑清單。</returns>
    public static async Task<IReadOnlyList<string>> SaveImagesAsync(
        byte[] pdfBytes,
        string outputDirectory,
        PdfRasterizationOptions? options = null,
        string fileNamePrefix = "page",
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileNamePrefix);

        PdfRasterizationOptions opts = options ?? new PdfRasterizationOptions();
        _ = opts.ComputeTargetPixelSize(595.0, 842.0);
        string safePrefix = ValidateFileNamePrefix(fileNamePrefix);
        ct.ThrowIfCancellationRequested();

        IPdfPageRasterizer activeRasterizer = MorionDocumentGraphicsBootstrap.PageRasterizer;
        if (opts.Format != PdfRasterImageFormat.Png || activeRasterizer is not MorionPdfRasterizer morionRasterizer)
        {
            return await PdfRasterizationPipeline.SavePagesAsImagesAsync(
                pdfBytes, outputDirectory, activeRasterizer, opts, safePrefix, ct)
                .ConfigureAwait(false);
        }

        IReadOnlyList<PdfPageRenderScene> scenes =
            PdfRasterizationPipeline.ExtractScenes(pdfBytes, opts.PageNumbers, opts.ReadOptions);
        if (scenes.Count == 0)
            return [];

        string fullDir = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullDir);
        string dirWithSep = fullDir.EndsWith(Path.DirectorySeparatorChar)
            ? fullDir
            : fullDir + Path.DirectorySeparatorChar;
        var written = new List<string>(scenes.Count);

        for (int i = 0; i < scenes.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            PdfPageRenderScene scene = scenes[i];
            string targetPath = Path.GetFullPath(Path.Combine(
                fullDir,
                string.Create(CultureInfo.InvariantCulture, $"{safePrefix}-{scene.PageNumber}.png")));
            if (!targetPath.StartsWith(dirWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("File name prefix resolves outside the target output directory.", nameof(fileNamePrefix));
            }

            (int widthPx, int heightPx) = morionRasterizer.RenderSceneToPooledRgba(scene, opts, out byte[] rentedRgba, out int byteLen);
            try
            {
                string savedPath = PdfAtomicPngWriter.SaveRgbaSpanToPngFile(rentedRgba.AsSpan(0, byteLen), widthPx, heightPx, targetPath);
                written.Add(savedPath);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rentedRgba);
            }
        }

        return written;
    }

    private static string ValidateFileNamePrefix(string fileNamePrefix)
    {
        string safe = fileNamePrefix.Trim();
        if (safe.Length == 0 ||
            safe.Contains("..", StringComparison.Ordinal) ||
            safe.AsSpan().IndexOfAny(ForbiddenPrefixChars) >= 0 ||
            safe.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("File name prefix contains invalid path characters.", nameof(fileNamePrefix));
        }

        return safe;
    }

    /// <summary>
    /// 使用 <see cref="MorionPdfRasterizer.Default"/> 渲染兩份 PDF 指定頁並透過
    /// <see cref="PdfPixelDiffEngine.ComputeDiff"/> 執行純記憶體像素級視覺回歸比對與熱力圖產生。
    /// </summary>
    /// <param name="leftPdfBytes">基準 PDF 位元組。</param>
    /// <param name="rightPdfBytes">待測 PDF 位元組。</param>
    /// <param name="page">目標比較頁碼（1-based，預設 1）。</param>
    /// <param name="dpi">比對用光柵解析度（預設 150）。</param>
    /// <param name="pixelDeltaThreshold">像素色彩通道容許誤差閾值（預設 4）。</param>
    /// <param name="maxHeatmapEdgePx">差異熱力圖最大邊長像素（預設 1024）。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>包含變動像素數、百分比與熱力圖 PNG 的 <see cref="PdfImagePixelDiffResult"/>。</returns>
    public static async Task<PdfImagePixelDiffResult> ComparePagesAsync(
        byte[] leftPdfBytes,
        byte[] rightPdfBytes,
        int page = 1,
        double dpi = 150.0,
        byte pixelDeltaThreshold = 4,
        int maxHeatmapEdgePx = 1024,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(leftPdfBytes);
        ArgumentNullException.ThrowIfNull(rightPdfBytes);
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxHeatmapEdgePx, 0);
        var validationOpts = new PdfRasterizationOptions { Dpi = dpi, Format = PdfRasterImageFormat.Png };
        _ = validationOpts.ComputeTargetPixelSize(595.0, 842.0);
        ct.ThrowIfCancellationRequested();

        IPdfPageRasterizer activeRasterizer = MorionDocumentGraphicsBootstrap.PageRasterizer;
        if (activeRasterizer is MorionPdfRasterizer morionRasterizer)
        {
            IReadOnlyList<PdfPageRenderScene> leftScenes = PdfRasterizationPipeline.ExtractScenes(leftPdfBytes, [page]);
            IReadOnlyList<PdfPageRenderScene> rightScenes = PdfRasterizationPipeline.ExtractScenes(rightPdfBytes, [page]);

            if (leftScenes.Count == 0)
                throw new ArgumentOutOfRangeException(nameof(page), page, "Requested page does not exist in left PDF document.");
            if (rightScenes.Count == 0)
                throw new ArgumentOutOfRangeException(nameof(page), page, "Requested page does not exist in right PDF document.");

            byte[]? leftRented = null;
            byte[]? rightRented = null;
            try
            {
                (int leftW, int leftH) = morionRasterizer.RenderSceneToPooledRgba(leftScenes[0], validationOpts, out leftRented, out int leftLen);
                ct.ThrowIfCancellationRequested();
                (int rightW, int rightH) = morionRasterizer.RenderSceneToPooledRgba(rightScenes[0], validationOpts, out rightRented, out int rightLen);

                return PdfPixelDiffEngine.ComputeDiffSpan(
                    leftRented.AsSpan(0, leftLen), leftW, leftH,
                    rightRented.AsSpan(0, rightLen), rightW, rightH,
                    pixelDeltaThreshold,
                    maxHeatmapEdgePx);
            }
            finally
            {
                if (rightRented is { Length: > 0 }) ArrayPool<byte>.Shared.Return(rightRented);
                if (leftRented is { Length: > 0 }) ArrayPool<byte>.Shared.Return(leftRented);
            }
        }

        var opts = new PdfRasterizationOptions { Dpi = dpi, Format = PdfRasterImageFormat.RawRgba32 };
        PdfRasterizedPage leftPage = await PdfRasterizationPipeline.RasterizePageAsync(leftPdfBytes, page, activeRasterizer, opts, ct).ConfigureAwait(false);
        PdfRasterizedPage rightPage = await PdfRasterizationPipeline.RasterizePageAsync(rightPdfBytes, page, activeRasterizer, opts, ct).ConfigureAwait(false);
        (byte[] leftRgba, int customLeftW, int customLeftH) = EnsureRgbaPixels(leftPage);
        (byte[] rightRgba, int customRightW, int customRightH) = EnsureRgbaPixels(rightPage);

        return PdfPixelDiffEngine.ComputeDiff(
            leftRgba, customLeftW, customLeftH,
            rightRgba, customRightW, customRightH,
            pixelDeltaThreshold,
            maxHeatmapEdgePx);
    }

    private static (byte[] Rgba, int Width, int Height) EnsureRgbaPixels(PdfRasterizedPage page)
    {
        if (page.ImageBytes is null)
        {
            throw new InvalidOperationException($"Custom rasterizer returned null image bytes for format '{page.Format}'.");
        }

        if (page.Format == PdfRasterImageFormat.RawRgba32 &&
            page.WidthPx > 0 && page.HeightPx > 0 &&
            page.ImageBytes.LongLength == (long)page.WidthPx * page.HeightPx * 4L)
        {
            return (page.ImageBytes, page.WidthPx, page.HeightPx);
        }

        IDocumentImageCodecProvider? customCodec = DocumentGraphicsRegistry.ImageCodecProvider;
        if (customCodec is not null and not MorionGraphicsImageCodecProvider &&
            customCodec.TryDecode(page.ImageBytes, out DocumentRgbaImage? customDecoded) &&
            customDecoded.Width > 0 && customDecoded.Height > 0 &&
            customDecoded.RgbaPixels is { } customPixels &&
            customPixels.LongLength >= (long)customDecoded.Width * customDecoded.Height * 4L)
        {
            return (customPixels, customDecoded.Width, customDecoded.Height);
        }

        if (ImageCodec.TryDecode(page.ImageBytes, out RgbaImage? decoded, out _))
        {
            return (decoded.RgbaPixels, decoded.Width, decoded.Height);
        }

        throw new InvalidOperationException($"Custom rasterizer returned unsupported format '{page.Format}' that could not be decoded to RGBA32.");
    }
}
