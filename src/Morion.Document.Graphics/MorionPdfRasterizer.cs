using System;
using System.Buffers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Morion.Document.Pdf.Rendering;
using Morion.Graphics;
using Morion.Graphics.Drawing;
using Morion.Graphics.Imaging;
using Morion.Graphics.Surface;
using Morion.Graphics.Typography;
using Morion.Graphics.Vectors;

namespace Morion.Document.Graphics;

/// <summary>
/// 純託管、零 SkiaSharp、相容 NativeAOT 之 <see cref="IPdfPageRasterizer"/> 實作，
/// 完全基於 <c>Morion.Graphics</c>（<see cref="SoftwareGraphicsBackend"/>、<see cref="CommandBuffer"/>、
/// <see cref="FrameCanvas"/>、<see cref="ImageCodec"/>、<see cref="PngCodec"/>、<see cref="JpegEncoder"/> 與 <see cref="WebPEncoder"/>）
/// 將 <see cref="PdfPageRenderScene"/> 光柵化為 <c>RGBA8888</c>、PNG、JPEG 與 WebP 影像。
/// </summary>
public sealed class MorionPdfRasterizer : IPdfPageRasterizer
{
    private readonly string _defaultFontFamily;

    /// <summary>取得預設共用的 <see cref="MorionPdfRasterizer"/> 執行個體。</summary>
    public static MorionPdfRasterizer Default { get; } = new();

    /// <summary>
    /// 建立 <see cref="MorionPdfRasterizer"/> 執行個體，並可選指定預設字型家族名稱。
    /// </summary>
    /// <param name="defaultFontFamily">當 PDF 字型名稱未指定或空白時使用的預設字型家族名稱。</param>
    public MorionPdfRasterizer(string? defaultFontFamily = null)
    {
        _defaultFontFamily = string.IsNullOrWhiteSpace(defaultFontFamily)
            ? "Segoe UI"
            : defaultFontFamily.Trim();
    }

    /// <summary>
    /// 將單一 <see cref="PdfPageRenderScene"/> 渲染為 4 通道 <c>RGBA8888</c> 像素緩衝區及 <see cref="PdfPixelRect"/> 邊界。
    /// </summary>
    /// <param name="scene">由 PDF 頁面抽取出的場景描述。</param>
    /// <param name="options">選用之光柵化參數。</param>
    /// <returns>包含 RGBA8888 像素陣列與畫布邊界的元組。</returns>
    public (byte[] RgbaPixels, PdfPixelRect Bounds) RenderSceneToRgba(
        PdfPageRenderScene scene,
        PdfRasterizationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        PdfRasterizationOptions opts = options ?? new PdfRasterizationOptions();
        (int widthPx, int heightPx, double scale) = opts.ComputeTargetPixelSize(scene.WidthPt, scene.HeightPt);

        using WorkspaceLease lease = RenderToWorkspace(scene, opts, widthPx, heightPx, scale);
        try
        {
            byte[] rgba = CopyRgbaPixelsUninitialized(lease.Backend, widthPx, heightPx);
            return (rgba, new PdfPixelRect(0, 0, widthPx, heightPx));
        }
        catch
        {
            lease.MarkFaulted();
            throw;
        }
    }

    /// <summary>
    /// 將單一 <see cref="PdfPageRenderScene"/> 渲染至由 <see cref="ArrayPool{T}"/> 租借之緩衝區，供像素比對與原子存檔零 LOH 配置重用。
    /// </summary>
    internal (int Width, int Height) RenderSceneToPooledRgba(
        PdfPageRenderScene scene,
        PdfRasterizationOptions? options,
        out byte[] rentedRgba,
        out int byteLength)
    {
        ArgumentNullException.ThrowIfNull(scene);
        PdfRasterizationOptions opts = options ?? new PdfRasterizationOptions();
        (int widthPx, int heightPx, double scale) = opts.ComputeTargetPixelSize(scene.WidthPt, scene.HeightPt);
        byteLength = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(widthPx, heightPx);

        using WorkspaceLease lease = RenderToWorkspace(scene, opts, widthPx, heightPx, scale);
        rentedRgba = ArrayPool<byte>.Shared.Rent(byteLength);
        try
        {
            if (!lease.Backend.TryCopyRgba(rentedRgba.AsSpan(0, byteLength)))
            {
                throw new InvalidOperationException("Failed to extract RGBA8888 pixels from Morion.Graphics software surface.");
            }

            return (widthPx, heightPx);
        }
        catch
        {
            lease.MarkFaulted();
            ArrayPool<byte>.Shared.Return(rentedRgba);
            rentedRgba = [];
            throw;
        }
    }

    /// <summary>
    /// 非同步將單一 <see cref="PdfPageRenderInput"/> 光柵化為目標格式影像。
    /// </summary>
    /// <param name="input">單頁渲染輸入上下文。</param>
    /// <param name="options">解析度、格式與尺寸上限選項。</param>
    /// <param name="ct">取消權杖。</param>
    /// <returns>已編碼之 <see cref="PdfRasterizedPage"/> 結果。</returns>
    public Task<PdfRasterizedPage> RasterizePageAsync(
        PdfPageRenderInput input,
        PdfRasterizationOptions options,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(input.Scene);
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Format))
        {
            throw new ArgumentOutOfRangeException(nameof(options), options.Format, "Unsupported PDF raster image format.");
        }

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<PdfRasterizedPage>(ct);
        }

        return !Thread.CurrentThread.IsThreadPoolThread && SynchronizationContext.Current is not null
            ? OffloadRasterizePageAsync(this, input, options, ct)
            : Task.FromResult(RasterizePageCore(input, options, ct));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static Task<PdfRasterizedPage> OffloadRasterizePageAsync(
        MorionPdfRasterizer self,
        PdfPageRenderInput input,
        PdfRasterizationOptions options,
        CancellationToken ct) =>
        Task.Run(() => self.RasterizePageCore(input, options, ct), ct);

    private PdfRasterizedPage RasterizePageCore(
        PdfPageRenderInput input,
        PdfRasterizationOptions options,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        (int widthPx, int heightPx, double scale) = options.ComputeTargetPixelSize(input.Scene.WidthPt, input.Scene.HeightPt);
        using WorkspaceLease lease = RenderToWorkspace(input.Scene, options, widthPx, heightPx, scale);
        int quality = Math.Clamp(options.Quality, 1, 100);

        byte[] outputBytes;
        try
        {
            outputBytes = options.Format switch
            {
                PdfRasterImageFormat.Png => EncodePngPooled(lease.Backend, lease.PngWriter),
                PdfRasterImageFormat.RawRgba32 => CopyRgbaPixelsUninitialized(lease.Backend, widthPx, heightPx),
                PdfRasterImageFormat.Jpeg => EncodeJpegPooled(lease.Backend, widthPx, heightPx, quality),
                PdfRasterImageFormat.Webp => EncodeWebpPooled(lease.Backend, widthPx, heightPx, quality),
                _ => throw new ArgumentOutOfRangeException(nameof(options), options.Format, "Unsupported PDF raster image format.")
            };
        }
        catch
        {
            lease.MarkFaulted();
            throw;
        }

        return new PdfRasterizedPage(
            input.PageNumber,
            widthPx,
            heightPx,
            options.Dpi,
            options.Format,
            outputBytes);
    }

    private WorkspaceLease RenderToWorkspace(
        PdfPageRenderScene scene,
        PdfRasterizationOptions options,
        int widthPx,
        int heightPx,
        double scale)
    {
        WorkspaceLease lease = GraphicsRenderWorkspacePool.RentPdf(widthPx, heightPx);
        try
        {
            var bridge = new MorionGraphicsRenderCanvas(lease.Buffer, (float)scale, _defaultFontFamily);
            PdfPageScenePainter.Paint(scene, bridge, options);
            lease.Backend.Submit(lease.Buffer);
            return lease;
        }
        catch
        {
            lease.MarkFaulted();
            lease.Dispose();
            throw;
        }
    }

    private static byte[] CopyRgbaPixelsUninitialized(SoftwareGraphicsBackend backend, int widthPx, int heightPx)
    {
        int byteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(widthPx, heightPx);
        byte[] rgba = GC.AllocateUninitializedArray<byte>(byteLen);
        if (!backend.TryCopyRgba(rgba))
        {
            throw new InvalidOperationException("Failed to extract RGBA8888 pixels from Morion.Graphics software surface.");
        }

        return rgba;
    }

    private static byte[] EncodePngPooled(SoftwareGraphicsBackend backend, PooledByteBufferWriter pngWriter)
    {
        pngWriter.Reset();
        backend.EncodePng(pngWriter);
        return pngWriter.ToArray();
    }

    private static byte[] EncodeJpegPooled(SoftwareGraphicsBackend backend, int widthPx, int heightPx, int quality)
    {
        int byteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(widthPx, heightPx);
        byte[] rented = ArrayPool<byte>.Shared.Rent(byteLen);
        try
        {
            if (!backend.TryCopyRgba(rented.AsSpan(0, byteLen)))
            {
                throw new InvalidOperationException("Failed to extract RGBA8888 pixels from Morion.Graphics software surface.");
            }

            return JpegEncoder.Encode(new ReadOnlyMemory<byte>(rented, 0, byteLen), widthPx, heightPx, quality);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static byte[] EncodeWebpPooled(SoftwareGraphicsBackend backend, int widthPx, int heightPx, int quality)
    {
        int byteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(widthPx, heightPx);
        byte[] rented = ArrayPool<byte>.Shared.Rent(byteLen);
        try
        {
            Span<byte> rgbaSpan = rented.AsSpan(0, byteLen);
            if (!backend.TryCopyRgba(rgbaSpan))
            {
                throw new InvalidOperationException("Failed to extract RGBA8888 pixels from Morion.Graphics software surface.");
            }

            return quality >= 100
                ? WebPEncoder.EncodeLossless(rgbaSpan, widthPx, heightPx)
                : WebPEncoder.EncodeLossy(rgbaSpan, widthPx, heightPx, quality);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private sealed class MorionGraphicsRenderCanvas(
        CommandBuffer buffer,
        float scale,
        string defaultFontFamily) : IPdfRenderCanvas
    {
        public void Clear(string backgroundColorHex)
        {
            Color bg = ParseColor(backgroundColorHex, Color.White, 1.0);
            using var canvas = new FrameCanvas(buffer);
            canvas.Clear(bg);
        }

        public void FillLinearGradientRect(
            double xPt,
            double yPt,
            double widthPt,
            double heightPt,
            string startColorHex,
            string endColorHex,
            double angleDegrees)
        {
            if (!double.IsFinite(xPt) || !double.IsFinite(yPt) ||
                !double.IsFinite(widthPt) || !(widthPt >= 0.0) ||
                !double.IsFinite(heightPt) || !(heightPt >= 0.0))
            {
                return;
            }

            double safeAngle = double.IsFinite(angleDegrees) ? angleDegrees : 0.0;
            Color c0 = ParseColor(startColorHex, Color.White, 1.0);
            Color c1 = ParseColor(endColorHex, c0, 1.0);
            var rect = new RectF(
                (float)(xPt * scale),
                (float)(yPt * scale),
                MathF.Max(1f, (float)(widthPt * scale)),
                MathF.Max(1f, (float)(heightPt * scale)));

            using var canvas = new FrameCanvas(buffer);
            canvas.FillLinearGradient(
                rect,
                (float)safeAngle,
                0f,
                new GradientStop(0f, c0),
                new GradientStop(1f, c1));
        }

        public void DrawRectangle(
            double xPt,
            double yPt,
            double widthPt,
            double heightPt,
            double cornerRadiusPt,
            string? fillColorHex,
            string? strokeColorHex,
            double strokeWidthPt,
            double opacity)
        {
            if (!double.IsFinite(xPt) || !double.IsFinite(yPt) ||
                !double.IsFinite(widthPt) || !(widthPt >= 0.0) ||
                !double.IsFinite(heightPt) || !(heightPt >= 0.0) ||
                !double.IsFinite(opacity) || !(opacity > 0.0))
            {
                return;
            }

            var rect = new RectF(
                (float)(xPt * scale),
                (float)(yPt * scale),
                MathF.Max(0.5f, (float)(widthPt * scale)),
                MathF.Max(0.5f, (float)(heightPt * scale)));
            float radius = double.IsFinite(cornerRadiusPt) && cornerRadiusPt > 0.0
                ? (float)(cornerRadiusPt * scale)
                : 0f;

            using var canvas = new FrameCanvas(buffer);

            if (!string.IsNullOrWhiteSpace(fillColorHex))
            {
                Color fill = ParseColor(fillColorHex, Color.Transparent, opacity);
                if (fill.A > 0)
                {
                    if (radius > 0.1f)
                        canvas.FillRoundRect(rect, radius, Brush.Solid(fill));
                    else
                        canvas.FillRect(rect, Brush.Solid(fill));
                }
            }

            if (!string.IsNullOrWhiteSpace(strokeColorHex) && double.IsFinite(strokeWidthPt) && strokeWidthPt > 0.05)
            {
                Color strokeColor = ParseColor(strokeColorHex, Color.Black, opacity);
                if (strokeColor.A > 0)
                {
                    var stroke = new Stroke(strokeColor, (float)(strokeWidthPt * scale));
                    if (radius > 0.1f)
                        canvas.StrokeRoundRect(rect, radius, stroke);
                    else
                        canvas.StrokeRect(rect, stroke);
                }
            }
        }

        public void DrawLine(
            double x1Pt,
            double y1Pt,
            double x2Pt,
            double y2Pt,
            string colorHex,
            double widthPt,
            bool hasArrowHead)
        {
            if (!double.IsFinite(x1Pt) || !double.IsFinite(y1Pt) ||
                !double.IsFinite(x2Pt) || !double.IsFinite(y2Pt) ||
                !double.IsFinite(widthPt) || !(widthPt >= 0.0))
            {
                return;
            }

            Color color = ParseColor(colorHex, Color.Black, 1.0);
            if (color.A == 0) return;

            var a = new PointF((float)(x1Pt * scale), (float)(y1Pt * scale));
            var b = new PointF((float)(x2Pt * scale), (float)(y2Pt * scale));
            float strokeW = MathF.Max(0.25f * scale, (float)(widthPt * scale));

            using var canvas = new FrameCanvas(buffer);

            if (hasArrowHead)
            {
                float dx = b.X - a.X;
                float dy = b.Y - a.Y;
                float len = MathF.Sqrt((dx * dx) + (dy * dy));
                if (len > 0.5f * scale)
                {
                    float ux = dx / len;
                    float uy = dy / len;
                    float headLen = Math.Clamp(strokeW * 3.5f, 4f * scale, 12f * scale);
                    float wing = headLen * 0.5f;
                    PointF shaftEnd = len > headLen * 0.65f
                        ? new PointF(b.X - (ux * headLen * 0.5f), b.Y - (uy * headLen * 0.5f))
                        : b;
                    canvas.DrawLine(a, shaftEnd, new Stroke(color, strokeW, StrokeCap.Round, StrokeJoin.Round));
                    var pLeft = new PointF(b.X - (ux * headLen) + (uy * wing), b.Y - (uy * headLen) - (ux * wing));
                    var pRight = new PointF(b.X - (ux * headLen) - (uy * wing), b.Y - (uy * headLen) + (ux * wing));
                    canvas.FillPolygon(Brush.Solid(color), b, pLeft, pRight);
                    return;
                }
            }

            canvas.DrawLine(a, b, new Stroke(color, strokeW, StrokeCap.Round, StrokeJoin.Round));
        }

        public void DrawImage(
            ReadOnlySpan<byte> encodedImageBytes,
            string mimeType,
            double xPt,
            double yPt,
            double widthPt,
            double heightPt,
            double opacity)
        {
            if (encodedImageBytes.IsEmpty ||
                !double.IsFinite(opacity) ||
                !double.IsFinite(xPt) || !double.IsFinite(yPt) ||
                !double.IsFinite(widthPt) || !(widthPt > 0.0) ||
                !double.IsFinite(heightPt) || !(heightPt > 0.0))
            {
                return;
            }

            float clampedOpacity = (float)Math.Clamp(opacity, 0.0, 1.0);
            if (!(clampedOpacity > 0.001f)) return;

            var dest = new RectF(
                (float)xPt,
                (float)yPt,
                MathF.Max(1f, (float)widthPt),
                MathF.Max(1f, (float)heightPt));

            if (ImageCodec.TryDecode(encodedImageBytes, out RgbaImage? image, out _))
            {
                var destPx = new RectF(
                    (float)(xPt * scale),
                    (float)(yPt * scale),
                    MathF.Max(1f, (float)(widthPt * scale)),
                    MathF.Max(1f, (float)(heightPt * scale)));
                using var canvas = new FrameCanvas(buffer);
                canvas.DrawImage(image, destPx, sourceRect: null, opacity: clampedOpacity);
                return;
            }

            if (string.Equals(mimeType, "image/svg+xml", StringComparison.OrdinalIgnoreCase) ||
                ImageCodec.DetectFormat(encodedImageBytes) == ImageFormat.Svg)
            {
                TryDrawSvgImage(encodedImageBytes, dest, clampedOpacity);
            }
        }

        private void TryDrawSvgImage(ReadOnlySpan<byte> svgBytes, RectF destPt, float opacity)
        {
            try
            {
                if (!SvgSpanSanitizer.TryExtractSafeSvgMarkupSpan(svgBytes, out ReadOnlySpan<byte> cleanUtf8))
                {
                    return;
                }

                SvgDocument svgDoc = SvgDocument.Parse(Encoding.UTF8.GetString(cleanUtf8));
                MorionSvgRasterizerProvider.NormalizeSvgTextNodes(
                    svgDoc.Root,
                    inheritedFontSize: 16f,
                    inheritedFontFamily: defaultFontFamily,
                    inheritedWeight: 400,
                    cssRules: svgDoc.CssRules);
                var canvas = new FrameCanvas(buffer);
                try
                {
                    using FrameCanvas.TransformScope sc = canvas.Scale(scale, scale);
                    using FrameCanvas.OpacityScope op = opacity < 0.999f ? canvas.Opacity(opacity) : default;
                    SvgDocumentRenderer.Render(svgDoc, ref canvas, destPt);
                }
                finally
                {
                    canvas.Dispose();
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            {
                // Ignore malformed embedded SVG without aborting full-page rasterization.
            }
        }

        public void DrawPath(PdfRenderPath path)
        {
            if (path?.Segments is null || path.Segments.Count < 2) return;

            var vp = new VectorPath
            {
                FillType = path.EvenOddFill ? PathFillType.EvenOdd : PathFillType.Winding
            };
            for (int i = 0; i < path.Segments.Count; i++)
            {
                PdfPathSegment seg = path.Segments[i];
                switch (seg.Verb)
                {
                    case PdfPathVerb.MoveTo:
                        if (!double.IsFinite(seg.X1Pt) || !double.IsFinite(seg.Y1Pt)) return;
                        vp.MoveTo((float)seg.X1Pt, (float)seg.Y1Pt);
                        break;
                    case PdfPathVerb.LineTo:
                        if (!double.IsFinite(seg.X1Pt) || !double.IsFinite(seg.Y1Pt)) return;
                        vp.LineTo((float)seg.X1Pt, (float)seg.Y1Pt);
                        break;
                    case PdfPathVerb.CubicTo:
                        if (!double.IsFinite(seg.X1Pt) || !double.IsFinite(seg.Y1Pt) ||
                            !double.IsFinite(seg.X2Pt) || !double.IsFinite(seg.Y2Pt) ||
                            !double.IsFinite(seg.X3Pt) || !double.IsFinite(seg.Y3Pt)) return;
                        vp.CubicTo(
                            (float)seg.X1Pt, (float)seg.Y1Pt,
                            (float)seg.X2Pt, (float)seg.Y2Pt,
                            (float)seg.X3Pt, (float)seg.Y3Pt);
                        break;
                    case PdfPathVerb.Close:
                        vp.Close();
                        break;
                }
            }

            if (vp.IsEmpty) return;

            using var canvas = new FrameCanvas(buffer);
            using var sc = canvas.Scale(scale, scale);

            if (!string.IsNullOrWhiteSpace(path.FillColorHex))
            {
                Color fill = ParseColor(path.FillColorHex, Color.Transparent, path.FillOpacity);
                if (fill.A > 0)
                {
                    canvas.DrawPath(vp, new Paint
                    {
                        Color = fill,
                        IsStroke = false,
                        Antialias = true
                    });
                }
            }

            if (!string.IsNullOrWhiteSpace(path.StrokeColorHex) && double.IsFinite(path.StrokeWidthPt) && path.StrokeWidthPt > 0.05)
            {
                Color stroke = ParseColor(path.StrokeColorHex, Color.Black, path.StrokeOpacity);
                if (stroke.A > 0)
                {
                    canvas.DrawPath(vp, new Paint
                    {
                        Color = stroke,
                        IsStroke = true,
                        StrokeWidth = (float)path.StrokeWidthPt,
                        StrokeCap = StrokeCap.Round,
                        StrokeJoin = StrokeJoin.Round,
                        Antialias = true
                    });
                }
            }
        }

        public void DrawText(PdfRenderTextRun run)
        {
            if (string.IsNullOrEmpty(run.Text) ||
                !double.IsFinite(run.FontSizePt) || !(run.FontSizePt > 0.0) ||
                !double.IsFinite(run.LeftPt))
            {
                return;
            }

            Color color = ParseColor(run.ColorHex, Color.Black, run.Opacity);
            if (color.A == 0) return;

            string cleanText = run.Text.AsSpan().IndexOfAny('\r', '\n') >= 0
                ? run.Text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ')
                : run.Text;
            if (cleanText.Length == 0) return;

            string resolvedFamily = ResolveFontFamily(run.FontName, run.IsMonospace, cleanText.AsSpan(), defaultFontFamily);
            int weight = run.IsBold ? 700 : 400;
            double originYPt = (double.IsFinite(run.BaselineTopDownPt) && (run.BaselineTopDownPt > 0.0 || run.TopPt <= 0.0))
                ? run.BaselineTopDownPt
                : run.TopPt + (run.FontSizePt * 0.85);
            if (!double.IsFinite(originYPt))
            {
                return;
            }

            double safeRightPt = double.IsFinite(run.RightPt) ? run.RightPt : run.LeftPt;
            double rotationDeg = double.IsFinite(run.RotationDegrees) ? run.RotationDegrees : 0.0;

            using var canvas = new FrameCanvas(buffer);
            if (Math.Abs(rotationDeg) > 0.05)
            {
                double rad = rotationDeg * (Math.PI / 180.0);
                double sinT = Math.Sin(rad);
                double cosT = Math.Cos(rad);
                double ascPt = Math.Max(1.0, run.FontSizePt) * 0.85;
                double descPt = Math.Max(1.0, run.FontSizePt) * 0.20;
                double originXPt;
                if (cosT >= 0.0)
                {
                    double minDx = Math.Min(0.0, Math.Min(-ascPt * sinT, descPt * sinT));
                    originXPt = run.LeftPt - minDx;
                }
                else
                {
                    double maxDx = Math.Max(0.0, Math.Max(-ascPt * sinT, descPt * sinT));
                    double anchorRight = safeRightPt > run.LeftPt ? safeRightPt : run.LeftPt;
                    originXPt = anchorRight - maxDx;
                }

                if (safeRightPt > run.LeftPt)
                {
                    originXPt = Math.Clamp(originXPt, run.LeftPt, safeRightPt);
                }

                float fontSizePt = Math.Clamp((float)run.FontSizePt, 4f, 400f);
                float sizeRatio = MathF.Max(0.05f, (float)run.FontSizePt / fontSizePt);
                var rotatedStyle = new TextStyle(resolvedFamily, fontSizePt, color, weight, run.IsItalic);
                float lineHeightPt = fontSizePt * 1.3f;
                float baselineOffsetPt = MathF.Round(MathF.Max(1f, lineHeightPt) * 0.78f);
                var boundsPt = new RectF(0f, -baselineOffsetPt, 32768f, lineHeightPt);

                using var sc = canvas.Scale(scale, scale);
                using var tr = canvas.Translate((float)originXPt, (float)originYPt);
                using var rot = canvas.RotateDegrees(-(float)rotationDeg);
                using var extraSc = MathF.Abs(sizeRatio - 1f) > 1e-3f ? canvas.Scale(sizeRatio, sizeRatio) : default;
                canvas.DrawText(cleanText, boundsPt, in rotatedStyle);
            }
            else
            {
                float rawFontSizePx = MathF.Max(0.5f, (float)(run.FontSizePt * scale));
                if (!float.IsFinite(rawFontSizePx))
                {
                    return;
                }

                if (rawFontSizePx is >= 4f and <= 400f)
                {
                    var style = new TextStyle(resolvedFamily, rawFontSizePx, color, weight, run.IsItalic);
                    float lineHeightPx = rawFontSizePx * 1.3f;
                    float baselineOffsetPx = MathF.Round(MathF.Max(1f, lineHeightPx) * 0.78f);
                    float targetBaselinePx = (float)(originYPt * scale);
                    float boxWidthPx = MathF.Max(16384f, (float)((safeRightPt - run.LeftPt) * scale) + (rawFontSizePx * 4f));
                    var boundsPx = new RectF((float)(run.LeftPt * scale), targetBaselinePx - baselineOffsetPx, boxWidthPx, lineHeightPx);

                    canvas.DrawText(cleanText, boundsPx, in style);
                }
                else
                {
                    const float refSize = 48f;
                    float pathScale = rawFontSizePx / refSize;
                    float refLineH = refSize * 1.3f;
                    float refBaselineOffset = MathF.Round(MathF.Max(1f, refLineH) * 0.78f);
                    var refStyle = new TextStyle(resolvedFamily, refSize, color, weight, run.IsItalic);
                    VectorPath textPath = TextLayoutEngine.GetTextPath(cleanText, in refStyle, new RectF(0f, -refBaselineOffset, 32768f, refLineH));
                    if (!textPath.IsEmpty)
                    {
                        using var tr = canvas.Translate((float)(run.LeftPt * scale), (float)(originYPt * scale));
                        using var sc = canvas.Scale(pathScale, pathScale);
                        canvas.DrawPath(textPath, new Paint { Color = color, IsStroke = false, Antialias = true });
                    }
                    else
                    {
                        float clampedPx = Math.Clamp(rawFontSizePx, 4f, 400f);
                        var fallbackStyle = new TextStyle(resolvedFamily, clampedPx, color, weight, run.IsItalic);
                        float lineH = clampedPx * 1.3f;
                        float baseOff = MathF.Round(MathF.Max(1f, lineH) * 0.78f);
                        canvas.DrawText(cleanText, new RectF((float)(run.LeftPt * scale), (float)(originYPt * scale) - baseOff, 16384f, lineH), in fallbackStyle);
                    }
                }
            }
        }

        private static string ResolveFontFamily(
            string? requestedFamily,
            bool isMonospace,
            ReadOnlySpan<char> text,
            string fallbackFamily)
        {
            string baseFamily = isMonospace
                ? "Consolas"
                : NormalizePdfFontFamily(requestedFamily, fallbackFamily);

            if (!ContainsCjk(text) || IsLikelyCjkFontFamily(baseFamily))
                return baseFamily;

            return baseFamily switch
            {
                "Segoe UI" => "Microsoft JhengHei, Noto Sans TC, Segoe UI",
                "Arial, Segoe UI" => "Microsoft JhengHei, Noto Sans TC, Arial, Segoe UI",
                "Times New Roman" => "Microsoft JhengHei, Noto Sans TC, Times New Roman",
                "Consolas" => "Microsoft JhengHei, Noto Sans TC, Consolas",
                _ => $"Microsoft JhengHei, Noto Sans TC, {baseFamily}"
            };
        }

        private static string NormalizePdfFontFamily(string? requestedFamily, string fallbackFamily)
        {
            if (string.IsNullOrWhiteSpace(requestedFamily))
                return fallbackFamily;

            ReadOnlySpan<char> span = requestedFamily.AsSpan().Trim();
            if (span.Length > 7 && span[6] == '+')
            {
                bool subsetTag = true;
                for (int i = 0; i < 6; i++)
                {
                    if (span[i] is < 'A' or > 'Z')
                    {
                        subsetTag = false;
                        break;
                    }
                }
                if (subsetTag)
                {
                    span = span[7..];
                }
            }

            int commaIdx = span.IndexOf(',');
            if (commaIdx > 0)
            {
                span = span[..commaIdx];
            }

            if (span.StartsWith("Helvetica", StringComparison.OrdinalIgnoreCase) ||
                span.StartsWith("Arial", StringComparison.OrdinalIgnoreCase))
            {
                return "Arial, Segoe UI";
            }

            if (span.StartsWith("Times", StringComparison.OrdinalIgnoreCase))
            {
                return "Times New Roman";
            }

            if (span.StartsWith("Courier", StringComparison.OrdinalIgnoreCase))
            {
                return "Consolas";
            }

            if (span.Contains("JhengHei", StringComparison.OrdinalIgnoreCase))
            {
                return "Microsoft JhengHei";
            }

            if (span.Contains("YaHei", StringComparison.OrdinalIgnoreCase))
            {
                return "Microsoft YaHei";
            }

            int dashIdx = span.LastIndexOf('-');
            if (dashIdx > 0)
            {
                ReadOnlySpan<char> suffix = span[(dashIdx + 1)..];
                if (suffix.Equals("Bold", StringComparison.OrdinalIgnoreCase) ||
                    suffix.Equals("Italic", StringComparison.OrdinalIgnoreCase) ||
                    suffix.Equals("Oblique", StringComparison.OrdinalIgnoreCase) ||
                    suffix.Equals("BoldItalic", StringComparison.OrdinalIgnoreCase) ||
                    suffix.Equals("BoldOblique", StringComparison.OrdinalIgnoreCase) ||
                    suffix.Equals("Regular", StringComparison.OrdinalIgnoreCase) ||
                    suffix.Equals("Roman", StringComparison.OrdinalIgnoreCase))
                {
                    span = span[..dashIdx];
                }
            }

            if (span.IsEmpty)
            {
                return fallbackFamily;
            }

            return span.Length == requestedFamily.Length ? requestedFamily : span.ToString();
        }

        private static bool ContainsCjk(ReadOnlySpan<char> text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] >= 0x2E80)
                {
                    return ContainsCjkSlow(text[i..]);
                }
            }

            return false;
        }

        private static bool ContainsCjkSlow(ReadOnlySpan<char> text)
        {
            foreach (Rune rune in text.EnumerateRunes())
            {
                int cp = rune.Value;
                if (cp is (>= 0x2E80 and <= 0x9FFF)
                    or (>= 0xAC00 and <= 0xD7AF)
                    or (>= 0xF900 and <= 0xFAFF)
                    or (>= 0xFE30 and <= 0xFE4F)
                    or (>= 0xFF00 and <= 0xFFEF)
                    or (>= 0x20000 and <= 0x323AF))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsLikelyCjkFontFamily(string family) =>
            family.Contains("JhengHei", StringComparison.OrdinalIgnoreCase)
            || family.Contains("YaHei", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Noto Sans TC", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Noto Sans SC", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Noto Sans JP", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Noto Sans KR", StringComparison.OrdinalIgnoreCase)
            || family.Contains("CJK", StringComparison.OrdinalIgnoreCase)
            || family.Contains("PingFang", StringComparison.OrdinalIgnoreCase)
            || family.Contains("MingLiU", StringComparison.OrdinalIgnoreCase)
            || family.Contains("SimSun", StringComparison.OrdinalIgnoreCase)
            || family.Contains("SimHei", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Heiti", StringComparison.OrdinalIgnoreCase)
            || family.Contains("Kai", StringComparison.OrdinalIgnoreCase);

        private static Color ParseColor(string? hex, Color fallback, double opacity)
        {
            if (!double.IsFinite(opacity) || !(opacity > 0.0))
            {
                return Color.Transparent;
            }

            float alphaScale = (float)Math.Clamp(opacity, 0.0, 1.0);
            if (string.IsNullOrWhiteSpace(hex))
                return fallback.ScaleAlpha(alphaScale);

            string trimmed = char.IsWhiteSpace(hex[0]) || char.IsWhiteSpace(hex[^1])
                ? hex.Trim()
                : hex;
            if (string.Equals(trimmed, "transparent", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, "#transparent", StringComparison.OrdinalIgnoreCase))
            {
                return Color.Transparent;
            }

            Color parsed = Color.TryParseHex(trimmed, out Color c) ? c : fallback;
            return parsed.ScaleAlpha(alphaScale);
        }
    }
}
