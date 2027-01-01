using System;
using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Morion.Graphics.Imaging;

namespace Morion.Document.Graphics;

/// <summary>
/// 描述兩幅光柵化 PDF 頁面影像之像素級差異比對結果與熱力圖 PNG 位元組。
/// </summary>
/// <param name="DimensionsMatch">兩幅影像的像素寬高是否完全一致。</param>
/// <param name="ChangedPixels">超出容許閾值的變動像素總數（尺寸不一致時為較大緩衝區的像素總數）。</param>
/// <param name="DiffPercentage">變動像素佔總像素數的百分比（0.0–100.0）。</param>
/// <param name="HeatmapPngBytes">以 <see cref="PngCodec"/> 編碼的紅／綠差異熱力圖 PNG 位元組。</param>
public sealed record PdfImagePixelDiffResult(
    bool DimensionsMatch,
    long ChangedPixels,
    double DiffPercentage,
    byte[] HeatmapPngBytes);

/// <summary>
/// 純託管零暫存檔 RGBA8888 像素差異比對引擎，透過 SIMD 向量掃描、池化熱力圖緩衝區與 <see cref="PngCodec"/> 產生紅／綠視覺回歸熱力圖。
/// </summary>
public static class PdfPixelDiffEngine
{
    private const int MaxSafeHeatmapEdgePx = 4096;

    /// <summary>
    /// 比較兩組 RGBA8888 像素緩衝區並產生差異統計與紅／綠熱力圖 PNG。
    /// </summary>
    /// <param name="leftRgba">基準影像的 RGBA8888 像素緩衝區。</param>
    /// <param name="leftW">基準影像寬度（像素）。</param>
    /// <param name="leftH">基準影像高度（像素）。</param>
    /// <param name="rightRgba">待測影像的 RGBA8888 像素緩衝區。</param>
    /// <param name="rightW">待測影像寬度（像素）。</param>
    /// <param name="rightH">待測影像高度（像素）。</param>
    /// <param name="pixelDeltaThreshold">單一色彩通道最大容許差值（預設 4）。</param>
    /// <param name="maxHeatmapEdgePx">輸出熱力圖的最大邊長像素（預設 1024）。</param>
    /// <returns>包含尺寸相符性、變動像素數、差異百分比與熱力圖 PNG 的 <see cref="PdfImagePixelDiffResult"/>。</returns>
    public static PdfImagePixelDiffResult ComputeDiff(
        byte[] leftRgba,
        int leftW,
        int leftH,
        byte[] rightRgba,
        int rightW,
        int rightH,
        byte pixelDeltaThreshold = 4,
        int maxHeatmapEdgePx = 1024)
    {
        ArgumentNullException.ThrowIfNull(leftRgba);
        ArgumentNullException.ThrowIfNull(rightRgba);
        return ComputeDiffSpan(
            leftRgba, leftW, leftH,
            rightRgba, rightW, rightH,
            pixelDeltaThreshold,
            maxHeatmapEdgePx);
    }

    internal static PdfImagePixelDiffResult ComputeDiffSpan(
        ReadOnlySpan<byte> leftRgba,
        int leftW,
        int leftH,
        ReadOnlySpan<byte> rightRgba,
        int rightW,
        int rightH,
        byte pixelDeltaThreshold,
        int maxHeatmapEdgePx)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(leftW, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(leftH, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(rightW, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(rightH, 0);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxHeatmapEdgePx, 0);

        long leftRequired = (long)leftW * leftH * 4L;
        long rightRequired = (long)rightW * rightH * 4L;
        if (leftRgba.Length < leftRequired)
        {
            throw new ArgumentException($"Left RGBA buffer length ({leftRgba.Length}) is smaller than required ({leftRequired}).", nameof(leftRgba));
        }

        if (rightRgba.Length < rightRequired)
        {
            throw new ArgumentException($"Right RGBA buffer length ({rightRgba.Length}) is smaller than required ({rightRequired}).", nameof(rightRgba));
        }

        if (leftW != rightW || leftH != rightH)
        {
            long maxPixels = Math.Max((long)leftW * leftH, (long)rightW * rightH);
            byte[] mismatchHeatmap = RenderDimensionMismatchHeatmap(
                leftRgba[..(int)leftRequired], leftW, leftH,
                rightRgba[..(int)rightRequired], rightW, rightH,
                pixelDeltaThreshold, maxHeatmapEdgePx);
            return new PdfImagePixelDiffResult(false, maxPixels, 100.0, mismatchHeatmap);
        }

        int byteCount = (int)leftRequired;
        ReadOnlySpan<byte> leftSlice = leftRgba[..byteCount];
        ReadOnlySpan<byte> rightSlice = rightRgba[..byteCount];

        long totalPixels = (long)leftW * leftH;
        long changedPixels = CountChangedPixelsSimd(leftSlice, rightSlice, pixelDeltaThreshold);
        double diffPercentage = totalPixels == 0 ? 0.0 : (changedPixels * 100.0) / totalPixels;
        byte[] heatmapPng = RenderDiffHeatmapPng(leftSlice, rightSlice, leftW, leftH, pixelDeltaThreshold, maxHeatmapEdgePx);
        return new PdfImagePixelDiffResult(true, changedPixels, diffPercentage, heatmapPng);
    }

    /// <summary>
    /// 以零配置 SIMD 向量算子計算兩組等長 RGBA8888 像素緩衝區中任一通道差值大於 <paramref name="pixelDeltaThreshold"/> 的像素總數。
    /// </summary>
    public static long CountChangedPixels(ReadOnlySpan<byte> leftRgba, ReadOnlySpan<byte> rightRgba, byte pixelDeltaThreshold = 4)
    {
        if (leftRgba.Length != rightRgba.Length || (leftRgba.Length & 3) != 0)
        {
            ThrowInvalidRgbaSpanLengths();
        }

        return CountChangedPixelsSimd(leftRgba, rightRgba, pixelDeltaThreshold);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowInvalidRgbaSpanLengths() =>
        throw new ArgumentException("Left and right RGBA spans must have identical byte lengths divisible by 4.");

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static long CountChangedPixelsSimd(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right, byte threshold)
    {
        long changed = 0;
        int i = 0;
        int len = left.Length;

        if (Vector256.IsHardwareAccelerated && len >= 32)
        {
            Vector256<byte> vThresh = Vector256.Create(threshold);
            while (i <= len - 32)
            {
                Vector256<byte> va = Vector256.Create<byte>(left.Slice(i, 32));
                Vector256<byte> vb = Vector256.Create<byte>(right.Slice(i, 32));
                if (va != vb)
                {
                    Vector256<byte> absDiff = Vector256.Max(va, vb) - Vector256.Min(va, vb);
                    Vector256<byte> gt = Vector256.GreaterThan(absDiff, vThresh);
                    Vector256<uint> unchangedLanes = Vector256.Equals(gt.AsUInt32(), Vector256<uint>.Zero);
                    uint eqBits = unchangedLanes.ExtractMostSignificantBits();
                    changed += BitOperations.PopCount((~eqBits) & 0xFFu);
                }

                i += 32;
            }
        }

        if (Vector128.IsHardwareAccelerated && i <= len - 16)
        {
            Vector128<byte> vThresh = Vector128.Create(threshold);
            while (i <= len - 16)
            {
                Vector128<byte> va = Vector128.Create<byte>(left.Slice(i, 16));
                Vector128<byte> vb = Vector128.Create<byte>(right.Slice(i, 16));
                if (va != vb)
                {
                    Vector128<byte> absDiff = Vector128.Max(va, vb) - Vector128.Min(va, vb);
                    Vector128<byte> gt = Vector128.GreaterThan(absDiff, vThresh);
                    Vector128<uint> unchangedLanes = Vector128.Equals(gt.AsUInt32(), Vector128<uint>.Zero);
                    uint eqBits = unchangedLanes.ExtractMostSignificantBits();
                    changed += BitOperations.PopCount((~eqBits) & 0xFu);
                }

                i += 16;
            }
        }

        for (; i <= len - 4; i += 4)
        {
            int dr = Math.Abs(left[i] - right[i]);
            int dg = Math.Abs(left[i + 1] - right[i + 1]);
            int db = Math.Abs(left[i + 2] - right[i + 2]);
            int da = Math.Abs(left[i + 3] - right[i + 3]);
            if (dr > threshold || dg > threshold || db > threshold || da > threshold)
            {
                changed++;
            }
        }

        return changed;
    }

    private static byte[] RenderDiffHeatmapPng(
        ReadOnlySpan<byte> leftRgba,
        ReadOnlySpan<byte> rightRgba,
        int width,
        int height,
        byte threshold,
        int maxEdgePx)
    {
        (int heatW, int heatH) = ComputeHeatmapSize(width, height, Math.Min(maxEdgePx, MaxSafeHeatmapEdgePx));
        int heatByteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(heatW, heatH);

        byte[]? rentedHeat = null;
        int[]? colBounds = null;
        try
        {
            rentedHeat = ArrayPool<byte>.Shared.Rent(heatByteLen);
            colBounds = ArrayPool<int>.Shared.Rent(heatW * 2);
            Span<byte> heatRgba = rentedHeat.AsSpan(0, heatByteLen);
            for (int hx = 0; hx < heatW; hx++)
            {
                int sx0 = (int)((long)hx * width / heatW);
                int sx1 = Math.Max(sx0 + 1, (int)((long)(hx + 1) * width / heatW));
                colBounds[hx * 2] = sx0;
                colBounds[(hx * 2) + 1] = sx1;
            }

            int srcRowStride = width * 4;
            for (int hy = 0; hy < heatH; hy++)
            {
                int sy0 = (int)((long)hy * height / heatH);
                int sy1 = Math.Max(sy0 + 1, (int)((long)(hy + 1) * height / heatH));
                int stripStart = sy0 * srcRowStride;
                int stripLen = (sy1 - sy0) * srcRowStride;
                int dstRowBase = hy * heatW * 4;

                if (leftRgba.Slice(stripStart, stripLen).SequenceEqual(rightRgba.Slice(stripStart, stripLen)))
                {
                    int sampleRowBase = sy0 * srcRowStride;
                    for (int hx = 0; hx < heatW; hx++)
                    {
                        int sampleOffset = sampleRowBase + (colBounds[hx * 2] * 4);
                        WriteUnchangedHeatmapPixel(heatRgba, dstRowBase + (hx * 4), leftRgba, sampleOffset);
                    }

                    continue;
                }

                for (int hx = 0; hx < heatW; hx++)
                {
                    int sx0 = colBounds[hx * 2];
                    int sx1 = colBounds[(hx * 2) + 1];

                    int maxDelta = 0;
                    int sampleOffset = ((sy0 * width) + sx0) * 4;
                    for (int sy = sy0; sy < sy1; sy++)
                    {
                        int rowBase = sy * srcRowStride;
                        for (int sx = sx0; sx < sx1; sx++)
                        {
                            int o = rowBase + (sx * 4);
                            int delta = Math.Max(
                                Math.Max(Math.Abs(leftRgba[o] - rightRgba[o]), Math.Abs(leftRgba[o + 1] - rightRgba[o + 1])),
                                Math.Max(Math.Abs(leftRgba[o + 2] - rightRgba[o + 2]), Math.Abs(leftRgba[o + 3] - rightRgba[o + 3])));
                            if (delta > maxDelta)
                            {
                                maxDelta = delta;
                            }
                        }
                    }

                    int dst = dstRowBase + (hx * 4);
                    if (maxDelta > threshold)
                    {
                        WriteChangedHeatmapPixel(heatRgba, dst, maxDelta, threshold);
                    }
                    else
                    {
                        WriteUnchangedHeatmapPixel(heatRgba, dst, leftRgba, sampleOffset);
                    }
                }
            }

            return PngCodec.Encode(heatRgba, heatW, heatH);
        }
        finally
        {
            if (colBounds is not null)
            {
                ArrayPool<int>.Shared.Return(colBounds);
            }

            if (rentedHeat is not null)
            {
                ArrayPool<byte>.Shared.Return(rentedHeat);
            }
        }
    }

    private static byte[] RenderDimensionMismatchHeatmap(
        ReadOnlySpan<byte> leftRgba,
        int leftW,
        int leftH,
        ReadOnlySpan<byte> rightRgba,
        int rightW,
        int rightH,
        byte threshold,
        int maxEdgePx)
    {
        int unionW = Math.Max(leftW, rightW);
        int unionH = Math.Max(leftH, rightH);
        (int heatW, int heatH) = ComputeHeatmapSize(unionW, unionH, Math.Min(maxEdgePx, MaxSafeHeatmapEdgePx));
        int heatByteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(heatW, heatH);

        byte[]? rentedHeat = null;
        int[]? colBounds = null;
        try
        {
            rentedHeat = ArrayPool<byte>.Shared.Rent(heatByteLen);
            colBounds = ArrayPool<int>.Shared.Rent(heatW * 2);
            Span<byte> heatRgba = rentedHeat.AsSpan(0, heatByteLen);
            for (int hx = 0; hx < heatW; hx++)
            {
                int sx0 = (int)((long)hx * unionW / heatW);
                int sx1 = Math.Max(sx0 + 1, (int)((long)(hx + 1) * unionW / heatW));
                colBounds[hx * 2] = sx0;
                colBounds[(hx * 2) + 1] = sx1;
            }

            for (int hy = 0; hy < heatH; hy++)
            {
                int sy0 = (int)((long)hy * unionH / heatH);
                int sy1 = Math.Max(sy0 + 1, (int)((long)(hy + 1) * unionH / heatH));
                int dstRowBase = hy * heatW * 4;

                for (int hx = 0; hx < heatW; hx++)
                {
                    int sx0 = colBounds[hx * 2];
                    int sx1 = colBounds[(hx * 2) + 1];
                    int dst = dstRowBase + (hx * 4);

                    if (sx1 > leftW || sx1 > rightW || sy1 > leftH || sy1 > rightH)
                    {
                        heatRgba[dst] = 220;
                        heatRgba[dst + 1] = 38;
                        heatRgba[dst + 2] = 38;
                        heatRgba[dst + 3] = 255;
                        continue;
                    }

                    int maxDelta = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                    {
                        int leftRow = sy * leftW * 4;
                        int rightRow = sy * rightW * 4;
                        for (int sx = sx0; sx < sx1; sx++)
                        {
                            int lo = leftRow + (sx * 4);
                            int ro = rightRow + (sx * 4);
                            int delta = Math.Max(
                                Math.Max(Math.Abs(leftRgba[lo] - rightRgba[ro]), Math.Abs(leftRgba[lo + 1] - rightRgba[ro + 1])),
                                Math.Max(Math.Abs(leftRgba[lo + 2] - rightRgba[ro + 2]), Math.Abs(leftRgba[lo + 3] - rightRgba[ro + 3])));
                            if (delta > maxDelta)
                            {
                                maxDelta = delta;
                            }
                        }
                    }

                    if (maxDelta > threshold)
                    {
                        WriteChangedHeatmapPixel(heatRgba, dst, maxDelta, threshold);
                    }
                    else
                    {
                        WriteUnchangedHeatmapPixel(heatRgba, dst, leftRgba, ((sy0 * leftW) + sx0) * 4);
                    }
                }
            }

            return PngCodec.Encode(heatRgba, heatW, heatH);
        }
        finally
        {
            if (colBounds is not null)
            {
                ArrayPool<int>.Shared.Return(colBounds);
            }

            if (rentedHeat is not null)
            {
                ArrayPool<byte>.Shared.Return(rentedHeat);
            }
        }
    }

    private static void WriteChangedHeatmapPixel(Span<byte> heatRgba, int dst, int maxDelta, byte threshold)
    {
        float intensity = Math.Clamp((float)(maxDelta - threshold) / Math.Max(1f, 255f - threshold), 0.35f, 1f);
        heatRgba[dst] = (byte)Math.Clamp(Math.Round(160f + (95f * intensity)), 0, 255);
        heatRgba[dst + 1] = (byte)Math.Clamp(Math.Round(48f * (1f - intensity)), 0, 255);
        heatRgba[dst + 2] = (byte)Math.Clamp(Math.Round(48f * (1f - intensity)), 0, 255);
        heatRgba[dst + 3] = 255;
    }

    private static void WriteUnchangedHeatmapPixel(Span<byte> heatRgba, int dst, ReadOnlySpan<byte> srcRgba, int sampleOffset)
    {
        int a = srcRgba[sampleOffset + 3];
        int invA = 255 - a;
        int effR = ((srcRgba[sampleOffset] * a) + (255 * invA) + 127) / 255;
        int effG = ((srcRgba[sampleOffset + 1] * a) + (255 * invA) + 127) / 255;
        int effB = ((srcRgba[sampleOffset + 2] * a) + (255 * invA) + 127) / 255;
        int luma = ((effR * 77) + (effG * 150) + (effB * 29)) >> 8;
        int muted = (luma * 3 / 10) + 20;
        heatRgba[dst] = (byte)Math.Clamp(muted / 2, 0, 255);
        heatRgba[dst + 1] = (byte)Math.Clamp(muted + 32, 0, 255);
        heatRgba[dst + 2] = (byte)Math.Clamp(muted / 2, 0, 255);
        heatRgba[dst + 3] = 255;
    }

    private static (int Width, int Height) ComputeHeatmapSize(int width, int height, int maxEdgePx)
    {
        int maxDim = Math.Max(width, height);
        if (maxDim <= maxEdgePx)
            return (width, height);

        double scale = (double)maxEdgePx / maxDim;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}
