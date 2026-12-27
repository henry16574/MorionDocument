using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Graphics;
using Morion.Document.Pdf.Rendering;
using SkiaSharp;

namespace Morion.Document.Benchmarks;

/// <summary>
/// Head-to-head SkiaSharp 4.x CPU baseline implementing <see cref="IPdfPageRasterizer"/>
/// and RGBA32 pixel-diff heatmap generation against identical <see cref="PdfPageRenderScene"/> inputs.
/// </summary>
internal sealed class SkiaBenchmarkRasterizer : IPdfPageRasterizer, IDisposable
{
    private readonly ConcurrentDictionary<(string Family, bool Bold, bool Italic), SKTypeface> _typefaces = new();
    private bool _disposed;

    public Task<PdfRasterizedPage> RasterizePageAsync(
        PdfPageRenderInput input,
        PdfRasterizationOptions options,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();

        (int widthPx, int heightPx, double scale) =
            options.ComputeTargetPixelSize(input.Scene.WidthPt, input.Scene.HeightPt);

        var surfaceInfo = new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
        using SKSurface surface = SKSurface.Create(surfaceInfo)
            ?? throw new InvalidOperationException("Failed to create offscreen SkiaSharp SKSurface.");

        SKCanvas canvas = surface.Canvas;
        canvas.Save();
        canvas.Scale((float)scale, (float)scale);

        var bridge = new SkiaRenderCanvas(canvas, this);
        PdfPageScenePainter.Paint(input.Scene, bridge, options);
        canvas.Restore();
        canvas.Flush();

        using SKImage snapshot = surface.Snapshot();
        byte[] encoded = EncodeSnapshot(snapshot, widthPx, heightPx, options.Format, options.Quality);
        return Task.FromResult(new PdfRasterizedPage(
            input.PageNumber, widthPx, heightPx, options.Dpi, options.Format, encoded));
    }

    public static PdfImagePixelDiffResult ComputePixelDiffSkiaSharp(
        byte[] leftRgba,
        int width,
        int height,
        byte[] rightRgba,
        byte pixelDeltaThreshold = 4,
        int maxHeatmapEdgePx = 1024)
    {
        long byteLen = (long)width * height * 4L;
        long changedPixels = 0;
        for (int i = 0; i < byteLen; i += 4)
        {
            int dr = Math.Abs(leftRgba[i] - rightRgba[i]);
            int dg = Math.Abs(leftRgba[i + 1] - rightRgba[i + 1]);
            int db = Math.Abs(leftRgba[i + 2] - rightRgba[i + 2]);
            int da = Math.Abs(leftRgba[i + 3] - rightRgba[i + 3]);
            if (dr > pixelDeltaThreshold || dg > pixelDeltaThreshold || db > pixelDeltaThreshold || da > pixelDeltaThreshold)
            {
                changedPixels++;
            }
        }

        int maxDim = Math.Max(width, height);
        int heatW = maxDim <= maxHeatmapEdgePx ? width : Math.Max(1, (int)Math.Round(width * ((double)maxHeatmapEdgePx / maxDim)));
        int heatH = maxDim <= maxHeatmapEdgePx ? height : Math.Max(1, (int)Math.Round(height * ((double)maxHeatmapEdgePx / maxDim)));

        var info = new SKImageInfo(heatW, heatH, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var bmp = new SKBitmap(info);
        byte[] heatRgba = new byte[heatW * heatH * 4];

        for (int hy = 0; hy < heatH; hy++)
        {
            int sy0 = (int)((long)hy * height / heatH);
            int sy1 = Math.Max(sy0 + 1, (int)((long)(hy + 1) * height / heatH));
            for (int hx = 0; hx < heatW; hx++)
            {
                int sx0 = (int)((long)hx * width / heatW);
                int sx1 = Math.Max(sx0 + 1, (int)((long)(hx + 1) * width / heatW));
                int maxDelta = 0;
                int sampleOffset = ((sy0 * width) + sx0) * 4;
                for (int sy = sy0; sy < sy1; sy++)
                {
                    int rowBase = sy * width * 4;
                    for (int sx = sx0; sx < sx1; sx++)
                    {
                        int o = rowBase + (sx * 4);
                        int delta = Math.Max(
                            Math.Max(Math.Abs(leftRgba[o] - rightRgba[o]), Math.Abs(leftRgba[o + 1] - rightRgba[o + 1])),
                            Math.Max(Math.Abs(leftRgba[o + 2] - rightRgba[o + 2]), Math.Abs(leftRgba[o + 3] - rightRgba[o + 3])));
                        if (delta > maxDelta) maxDelta = delta;
                    }
                }

                int dst = ((hy * heatW) + hx) * 4;
                if (maxDelta > pixelDeltaThreshold)
                {
                    heatRgba[dst] = 225;
                    heatRgba[dst + 1] = 36;
                    heatRgba[dst + 2] = 36;
                    heatRgba[dst + 3] = 255;
                }
                else
                {
                    int luma = ((leftRgba[sampleOffset] * 77) + (leftRgba[sampleOffset + 1] * 150) + (leftRgba[sampleOffset + 2] * 29)) >> 8;
                    int muted = (luma * 3 / 10) + 20;
                    heatRgba[dst] = (byte)Math.Clamp(muted / 2, 0, 255);
                    heatRgba[dst + 1] = (byte)Math.Clamp(muted + 32, 0, 255);
                    heatRgba[dst + 2] = (byte)Math.Clamp(muted / 2, 0, 255);
                    heatRgba[dst + 3] = 255;
                }
            }
        }

        Marshal.Copy(heatRgba, 0, bmp.GetPixels(), heatRgba.Length);
        using SKImage img = SKImage.FromBitmap(bmp);
        using SKData pngData = img.Encode(SKEncodedImageFormat.Png, 100);
        double pct = (changedPixels * 100.0) / Math.Max(1L, (long)width * height);
        return new PdfImagePixelDiffResult(true, changedPixels, pct, pngData.ToArray());
    }

    private SKTypeface ResolveTypeface(string? familyName, bool isMonospace, ReadOnlySpan<char> text, bool bold, bool italic)
    {
        string normalized = isMonospace ? "Consolas" : NormalizePdfFontFamily(familyName);
        if (ContainsCjk(text) && !normalized.Contains("JhengHei", StringComparison.OrdinalIgnoreCase) &&
            !normalized.Contains("YaHei", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Microsoft JhengHei";
        }

        return _typefaces.GetOrAdd((normalized, bold, italic), static key =>
        {
            SKFontStyle style = (key.Bold, key.Italic) switch
            {
                (true, true) => SKFontStyle.BoldItalic,
                (true, false) => SKFontStyle.Bold,
                (false, true) => SKFontStyle.Italic,
                _ => SKFontStyle.Normal
            };
            return SKTypeface.FromFamilyName(key.Family, style) ?? SKTypeface.Default;
        });
    }

    private static string NormalizePdfFontFamily(string? requestedFamily)
    {
        if (string.IsNullOrWhiteSpace(requestedFamily)) return "Segoe UI";
        ReadOnlySpan<char> span = requestedFamily.AsSpan().Trim();
        if (span.Length > 7 && span[6] == '+')
        {
            bool subsetTag = true;
            for (int i = 0; i < 6; i++)
            {
                if (span[i] is < 'A' or > 'Z') { subsetTag = false; break; }
            }
            if (subsetTag) span = span[7..];
        }
        int commaIdx = span.IndexOf(',');
        if (commaIdx > 0) span = span[..commaIdx];
        if (span.StartsWith("Helvetica", StringComparison.OrdinalIgnoreCase) || span.StartsWith("Arial", StringComparison.OrdinalIgnoreCase))
            return "Arial";
        if (span.StartsWith("Times", StringComparison.OrdinalIgnoreCase))
            return "Times New Roman";
        if (span.StartsWith("Courier", StringComparison.OrdinalIgnoreCase))
            return "Consolas";
        if (span.Contains("JhengHei", StringComparison.OrdinalIgnoreCase))
            return "Microsoft JhengHei";
        if (span.Contains("YaHei", StringComparison.OrdinalIgnoreCase))
            return "Microsoft YaHei";
        int dashIdx = span.IndexOf('-');
        if (dashIdx > 0) span = span[..dashIdx];
        return span.IsEmpty ? "Segoe UI" : span.ToString();
    }

    private static bool ContainsCjk(ReadOnlySpan<char> text)
    {
        foreach (Rune rune in text.EnumerateRunes())
        {
            int cp = rune.Value;
            if (cp is (>= 0x2E80 and <= 0x9FFF) or (>= 0xAC00 and <= 0xD7AF) or (>= 0xF900 and <= 0xFAFF) or (>= 0xFF00 and <= 0xFFEF) or (>= 0x20000 and <= 0x323AF))
                return true;
        }
        return false;
    }

    private static byte[] EncodeSnapshot(SKImage snapshot, int widthPx, int heightPx, PdfRasterImageFormat format, int quality)
    {
        switch (format)
        {
            case PdfRasterImageFormat.Jpeg:
            {
                using SKData data = snapshot.Encode(SKEncodedImageFormat.Jpeg, Math.Clamp(quality, 1, 100));
                return data.ToArray();
            }
            case PdfRasterImageFormat.Webp:
            {
                using SKData data = snapshot.Encode(SKEncodedImageFormat.Webp, Math.Clamp(quality, 1, 100));
                return data.ToArray();
            }
            case PdfRasterImageFormat.RawRgba32:
            {
                var unpremul = new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                using var bitmap = new SKBitmap(unpremul);
                if (!snapshot.ReadPixels(unpremul, bitmap.GetPixels(), unpremul.RowBytes, 0, 0))
                    throw new InvalidOperationException("Failed to read RGBA32 pixels from SkiaSharp surface.");
                byte[] rgba = new byte[widthPx * heightPx * 4];
                Marshal.Copy(bitmap.GetPixels(), rgba, 0, rgba.Length);
                return rgba;
            }
            default:
            {
                using SKData data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
                return data.ToArray();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (SKTypeface tf in _typefaces.Values)
        {
            tf.Dispose();
        }
        _typefaces.Clear();
    }

    private sealed class SkiaRenderCanvas(SKCanvas canvas, SkiaBenchmarkRasterizer owner) : IPdfRenderCanvas
    {
        public void Clear(string backgroundColorHex) =>
            canvas.Clear(ParseColor(backgroundColorHex, SKColors.White, 1.0));

        public void FillLinearGradientRect(
            double xPt, double yPt, double widthPt, double heightPt,
            string startColorHex, string endColorHex, double angleDegrees)
        {
            var rect = SKRect.Create((float)xPt, (float)yPt, (float)widthPt, (float)heightPt);
            double rad = angleDegrees * Math.PI / 180.0;
            float cx = rect.MidX;
            float cy = rect.MidY;
            float half = MathF.Max(rect.Width, rect.Height) * 0.5f;
            float dx = (float)Math.Cos(rad) * half;
            float dy = (float)Math.Sin(rad) * half;

            using SKShader shader = SKShader.CreateLinearGradient(
                new SKPoint(cx - dx, cy - dy),
                new SKPoint(cx + dx, cy + dy),
                [ParseColor(startColorHex, SKColors.White, 1.0), ParseColor(endColorHex, SKColors.White, 1.0)],
                [0f, 1f],
                SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader, Style = SKPaintStyle.Fill, IsAntialias = true };
            canvas.DrawRect(rect, paint);
        }

        public void DrawRectangle(
            double xPt, double yPt, double widthPt, double heightPt, double cornerRadiusPt,
            string? fillColorHex, string? strokeColorHex, double strokeWidthPt, double opacity)
        {
            var rect = SKRect.Create((float)xPt, (float)yPt, (float)widthPt, (float)heightPt);
            float r = (float)Math.Max(0.0, cornerRadiusPt);
            if (!string.IsNullOrWhiteSpace(fillColorHex))
            {
                using var fill = new SKPaint { Color = ParseColor(fillColorHex, SKColors.Transparent, opacity), Style = SKPaintStyle.Fill, IsAntialias = true };
                if (r > 0.1f) canvas.DrawRoundRect(rect, r, r, fill);
                else canvas.DrawRect(rect, fill);
            }
            if (!string.IsNullOrWhiteSpace(strokeColorHex) && strokeWidthPt > 0.05)
            {
                using var stroke = new SKPaint
                {
                    Color = ParseColor(strokeColorHex, SKColors.Black, opacity),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)strokeWidthPt,
                    IsAntialias = true
                };
                if (r > 0.1f) canvas.DrawRoundRect(rect, r, r, stroke);
                else canvas.DrawRect(rect, stroke);
            }
        }

        public void DrawLine(double x1Pt, double y1Pt, double x2Pt, double y2Pt, string colorHex, double widthPt, bool hasArrowHead)
        {
            using var paint = new SKPaint
            {
                Color = ParseColor(colorHex, SKColors.Black, 1.0),
                Style = SKPaintStyle.Stroke,
                StrokeWidth = (float)Math.Max(0.25, widthPt),
                StrokeCap = SKStrokeCap.Round,
                IsAntialias = true
            };
            canvas.DrawLine((float)x1Pt, (float)y1Pt, (float)x2Pt, (float)y2Pt, paint);
        }

        public void DrawImage(ReadOnlySpan<byte> encodedImageBytes, string mimeType, double xPt, double yPt, double widthPt, double heightPt, double opacity)
        {
            if (encodedImageBytes.IsEmpty) return;
            using SKData data = SKData.CreateCopy(encodedImageBytes);
            using SKImage? image = SKImage.FromEncodedData(data);
            if (image is null) return;
            var dest = SKRect.Create((float)xPt, (float)yPt, (float)widthPt, (float)heightPt);
            var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            using var paint = new SKPaint
            {
                Color = SKColors.White.WithAlpha((byte)Math.Clamp(Math.Round(opacity * 255.0), 0, 255)),
                IsAntialias = true
            };
            canvas.DrawImage(image, dest, sampling, paint);
        }

        public void DrawPath(PdfRenderPath path)
        {
            if (path.Segments.Count < 2) return;
            using var builder = new SKPathBuilder
            {
                FillType = path.EvenOddFill ? SKPathFillType.EvenOdd : SKPathFillType.Winding
            };
            for (int i = 0; i < path.Segments.Count; i++)
            {
                PdfPathSegment s = path.Segments[i];
                switch (s.Verb)
                {
                    case PdfPathVerb.MoveTo: builder.MoveTo((float)s.X1Pt, (float)s.Y1Pt); break;
                    case PdfPathVerb.LineTo: builder.LineTo((float)s.X1Pt, (float)s.Y1Pt); break;
                    case PdfPathVerb.CubicTo: builder.CubicTo((float)s.X1Pt, (float)s.Y1Pt, (float)s.X2Pt, (float)s.Y2Pt, (float)s.X3Pt, (float)s.Y3Pt); break;
                    case PdfPathVerb.Close: builder.Close(); break;
                }
            }
            using SKPath skPath = builder.Detach();
            if (!string.IsNullOrWhiteSpace(path.FillColorHex))
            {
                using var fill = new SKPaint { Color = ParseColor(path.FillColorHex, SKColors.Transparent, path.FillOpacity), Style = SKPaintStyle.Fill, IsAntialias = true };
                canvas.DrawPath(skPath, fill);
            }
            if (!string.IsNullOrWhiteSpace(path.StrokeColorHex) && path.StrokeWidthPt > 0.05)
            {
                using var stroke = new SKPaint
                {
                    Color = ParseColor(path.StrokeColorHex, SKColors.Black, path.StrokeOpacity),
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = (float)path.StrokeWidthPt,
                    IsAntialias = true
                };
                canvas.DrawPath(skPath, stroke);
            }
        }

        public void DrawText(PdfRenderTextRun run)
        {
            if (string.IsNullOrEmpty(run.Text)) return;
            SKTypeface tf = owner.ResolveTypeface(run.FontName, run.IsMonospace, run.Text.AsSpan(), run.IsBold, run.IsItalic);
            using var font = new SKFont(tf, (float)Math.Clamp(run.FontSizePt, 1.0, 1000.0)) { Subpixel = true };
            using var paint = new SKPaint
            {
                Color = ParseColor(run.ColorHex, SKColors.Black, run.Opacity),
                Style = SKPaintStyle.Fill,
                IsAntialias = true
            };
            float x = (float)run.LeftPt;
            double originYPt = (run.BaselineTopDownPt > 0.0 || run.TopPt <= 0.0)
                ? run.BaselineTopDownPt
                : run.TopPt + (run.FontSizePt * 0.85);
            float y = (float)originYPt;
            if (Math.Abs(run.RotationDegrees) > 0.05)
            {
                canvas.Save();
                canvas.RotateDegrees(-(float)run.RotationDegrees, x, y);
                canvas.DrawText(run.Text, x, y, SKTextAlign.Left, font, paint);
                canvas.Restore();
            }
            else
            {
                canvas.DrawText(run.Text, x, y, SKTextAlign.Left, font, paint);
            }
        }

        private static SKColor ParseColor(string? hex, SKColor fallback, double opacity)
        {
            double clamped = Math.Clamp(opacity, 0.0, 1.0);
            if (string.IsNullOrWhiteSpace(hex))
                return fallback.WithAlpha((byte)Math.Round(fallback.Alpha * clamped));

            ReadOnlySpan<char> s = hex.AsSpan().Trim();
            if (s.StartsWith('#')) s = s[1..];
            if (s.Length == 6 &&
                byte.TryParse(s[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
                byte.TryParse(s.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
                byte.TryParse(s.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            {
                return new SKColor(r, g, b, (byte)Math.Round(255.0 * clamped));
            }
            if (s.Length == 8 &&
                byte.TryParse(s[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a8) &&
                byte.TryParse(s.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r8) &&
                byte.TryParse(s.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g8) &&
                byte.TryParse(s.Slice(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b8))
            {
                return new SKColor(r8, g8, b8, (byte)Math.Round(a8 * clamped));
            }
            return fallback.WithAlpha((byte)Math.Round(fallback.Alpha * clamped));
        }
    }
}
