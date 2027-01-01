using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Morion.Document.Pdf.Rendering;

/// <summary>
/// 目標 PDF 頁面光柵化輸出影像格式。
/// </summary>
public enum PdfRasterImageFormat
{
    /// <summary>無損 PNG 影像。</summary>
    Png = 0,
    /// <summary>JPEG 影像（套用 <see cref="PdfRasterizationOptions.Quality"/>）。</summary>
    Jpeg = 1,
    /// <summary>WebP 影像（套用 <see cref="PdfRasterizationOptions.Quality"/>）。</summary>
    Webp = 2,
    /// <summary>未壓縮 RGBA32 原始像素陣列（<c>WidthPx * HeightPx * 4</c>）。</summary>
    RawRgba32 = 3
}

/// <summary>
/// 由 PDF 頁面抽取並正規化為由上而下座標（pt）的單一文字繪製執行項。
/// </summary>
public sealed record PdfRenderTextRun(
    string Text,
    double LeftPt,
    double TopPt,
    double RightPt,
    double BottomPt,
    double BaselineTopDownPt,
    double FontSizePt,
    bool IsBold,
    bool IsItalic,
    bool IsMonospace,
    string ColorHex,
    string FontName,
    double Opacity,
    double RotationDegrees,
    int DrawOrder);

/// <summary>
/// 由 PDF 頁面抽取的向量矩形／圓角卡片圖元（由上而下座標 pt）。
/// </summary>
public sealed record PdfRenderRect(
    double LeftPt,
    double TopPt,
    double WidthPt,
    double HeightPt,
    string? FillColorHex,
    string? StrokeColorHex,
    double StrokeWidthPt,
    double CornerRadiusPt,
    double Opacity,
    int DrawOrder);

/// <summary>
/// 由 PDF 頁面抽取的向量線段或附箭頭連接線圖元（由上而下座標 pt）。
/// </summary>
public sealed record PdfRenderRule(
    double X1Pt,
    double Y1Pt,
    double X2Pt,
    double Y2Pt,
    string ColorHex,
    double WidthPt,
    bool HasArrowHead,
    int DrawOrder);

/// <summary>
/// 由 PDF 頁面抽取的內嵌點陣影像圖元（含已封裝 PNG/JPEG 位元組與放置邊界 pt）。
/// </summary>
public sealed record PdfRenderImage(
    byte[] EncodedBytes,
    string MimeType,
    int NaturalWidthPx,
    int NaturalHeightPx,
    double LeftPt,
    double TopPt,
    double WidthPt,
    double HeightPt,
    double Opacity,
    int DrawOrder);

/// <summary>
/// 向量路徑命令類型（用於描述非矩形貝茲曲線、圓弧、多邊形與複合輪廓）。
/// </summary>
public enum PdfPathVerb : byte
{
    /// <summary>移動目前點並開啟新子路徑（<c>M x1 y1</c>）。</summary>
    MoveTo = 0,
    /// <summary>直線段至終點（<c>L x1 y1</c>）。</summary>
    LineTo = 1,
    /// <summary>三次貝茲曲線（<c>C x1 y1 x2 y2 x3 y3</c>）。</summary>
    CubicTo = 2,
    /// <summary>閉合目前子路徑（<c>Z</c>）。</summary>
    Close = 3
}

/// <summary>
/// 由上而下座標（pt）表示的單一向量路徑區段指令。
/// </summary>
public readonly record struct PdfPathSegment(
    PdfPathVerb Verb,
    double X1Pt,
    double Y1Pt,
    double X2Pt = 0.0,
    double Y2Pt = 0.0,
    double X3Pt = 0.0,
    double Y3Pt = 0.0);

/// <summary>
/// 由 PDF 頁面抽取的任意向量路徑圖元（貝茲曲線、圓／橢圓、多邊形、SVG 路徑等，由上而下座標 pt）。
/// </summary>
public sealed record PdfRenderPath(
    IReadOnlyList<PdfPathSegment> Segments,
    string? FillColorHex,
    string? StrokeColorHex,
    double StrokeWidthPt,
    bool EvenOddFill,
    double FillOpacity,
    double StrokeOpacity,
    int DrawOrder);

/// <summary>
/// 單一 PDF 頁面完整的由上而下視覺場景描述，可供 SkiaSharp、<c>Morion.Graphics</c> 或任何 2D 畫布後端重繪。
/// </summary>
public sealed record PdfPageRenderScene(
    int PageNumber,
    double WidthPt,
    double HeightPt,
    string? BackgroundColorHex,
    string? BackgroundGradientEndHex,
    double BackgroundGradientAngle,
    PdfRenderImage? BackgroundImage,
    IReadOnlyList<PdfRenderTextRun> TextRuns,
    IReadOnlyList<PdfRenderRect> Rectangles,
    IReadOnlyList<PdfRenderRule> Rules,
    IReadOnlyList<PdfRenderImage> Images,
    IReadOnlyList<PdfRenderPath>? Paths = null);

/// <summary>
/// 傳遞予 <see cref="IPdfPageRasterizer"/> 的單頁渲染輸入上下文。
/// </summary>
public sealed record PdfPageRenderInput(
    int PageNumber,
    int TotalPages,
    PdfPageRenderScene Scene,
    ReadOnlyMemory<byte> SourcePdfBytes,
    string? SvgMarkup = null);

/// <summary>
/// PDF 頁面光柵化輸出的影像結果。
/// </summary>
public sealed record PdfRasterizedPage(
    int PageNumber,
    int WidthPx,
    int HeightPx,
    double Dpi,
    PdfRasterImageFormat Format,
    byte[] ImageBytes);

/// <summary>
/// PDF 頁面光柵化設定選項（解析度、編碼格式、尺寸上限、目標頁碼與 SVG 選項）。
/// </summary>
public sealed class PdfRasterizationOptions
{
    /// <summary>輸出解析度（DPI）。預設為 <c>150.0</c>，合法範圍 <c>(0, 2400]</c>。</summary>
    public double Dpi { get; set; } = 150.0;

    /// <summary>輸出影像編碼格式。預設為 <see cref="PdfRasterImageFormat.Png"/>。</summary>
    public PdfRasterImageFormat Format { get; set; } = PdfRasterImageFormat.Png;

    /// <summary>有損格式（JPEG / WebP）編碼品質（1–100）。預設為 <c>90</c>。</summary>
    public int Quality { get; set; } = 90;

    /// <summary>頁面預設背景色（Hex，例如 <c>"#FFFFFF"</c>）。</summary>
    public string BackgroundColorHex { get; set; } = "#FFFFFF";

    /// <summary>選用：限制輸出影像最大寬度（像素），超出時依長寬比等比例縮放。</summary>
    public int? MaxWidthPx { get; set; }

    /// <summary>選用：限制輸出影像最大高度（像素），超出時依長寬比等比例縮放。</summary>
    public int? MaxHeightPx { get; set; }

    /// <summary>是否在 <see cref="PdfPageRenderInput.SvgMarkup"/> 中一併產生單頁 SVG 向量標記。</summary>
    public bool IncludeSvgMarkup { get; set; }

    /// <summary>選用：僅光柵化指定之 1-based 頁碼集合；<see langword="null"/> 表示處理全頁。</summary>
    public IReadOnlyList<int>? PageNumbers { get; set; }

    /// <summary>選用：開啟來源 PDF（如加密密碼）之讀取選項。</summary>
    public PdfReadOptions? ReadOptions { get; set; }

    /// <summary>
    /// 驗證目前選項並依頁面點數大小計算目標像素尺寸與縮放倍率（保持長寬比）。
    /// </summary>
    public (int WidthPx, int HeightPx, double Scale) ComputeTargetPixelSize(double pageWidthPt, double pageHeightPt)
    {
        Validate(paramName: null);
        DocumentNumericGuard.ThrowIfNotFinite(pageWidthPt);
        DocumentNumericGuard.ThrowIfNotFinite(pageHeightPt);

        double safeW = Math.Max(1.0, pageWidthPt);
        double safeH = Math.Max(1.0, pageHeightPt);
        double scale = Dpi / 72.0;

        if (MaxWidthPx.HasValue && safeW * scale > MaxWidthPx.Value)
            scale = Math.Min(scale, MaxWidthPx.Value / safeW);
        if (MaxHeightPx.HasValue && safeH * scale > MaxHeightPx.Value)
            scale = Math.Min(scale, MaxHeightPx.Value / safeH);

        int widthPx = Math.Max(1, (int)Math.Round(safeW * scale));
        int heightPx = Math.Max(1, (int)Math.Round(safeH * scale));
        return (widthPx, heightPx, scale);
    }

    internal void Validate(string? paramName)
    {
        if (Dpi <= 0.0 || Dpi > 2400.0 || double.IsNaN(Dpi) || double.IsInfinity(Dpi))
            throw new ArgumentOutOfRangeException(paramName, Dpi, "Dpi must be within (0, 2400].");
        if (Quality is < 1 or > 100)
            throw new ArgumentOutOfRangeException(paramName, Quality, "Quality must be between 1 and 100.");
        if (MaxWidthPx.HasValue && MaxWidthPx.Value <= 0)
            throw new ArgumentOutOfRangeException(paramName, MaxWidthPx.Value, "MaxWidthPx must be greater than 0.");
        if (MaxHeightPx.HasValue && MaxHeightPx.Value <= 0)
            throw new ArgumentOutOfRangeException(paramName, MaxHeightPx.Value, "MaxHeightPx must be greater than 0.");
    }
}

/// <summary>
/// 可插拔 PDF 頁面光柵化引擎介面，供 SkiaSharp、<c>Morion.Graphics</c> 或外部算圖後端實作。
/// </summary>
public interface IPdfPageRasterizer
{
    /// <summary>
    /// 將單一 <see cref="PdfPageRenderInput"/> 頁面光柵化為目標格式影像。
    /// </summary>
    Task<PdfRasterizedPage> RasterizePageAsync(
        PdfPageRenderInput input,
        PdfRasterizationOptions options,
        CancellationToken ct = default);
}

/// <summary>
/// 與繪圖程式庫無關之最小 2D 向量畫布抽象橋接介面，讓 SkiaSharp、<c>Morion.Graphics</c>、Direct2D 或 Cairo
/// 可直接重放 <see cref="PdfPageScenePainter.Paint"/> 發出的繪圖指令。
/// </summary>
public interface IPdfRenderCanvas
{
    /// <summary>以指定背景色清空畫布。</summary>
    void Clear(string backgroundColorHex);

    /// <summary>繪製線性漸層填充矩形。</summary>
    void FillLinearGradientRect(
        double xPt,
        double yPt,
        double widthPt,
        double heightPt,
        string startColorHex,
        string endColorHex,
        double angleDegrees);

    /// <summary>繪製矩形或圓角矩形（支援填色、描邊與透明度）。</summary>
    void DrawRectangle(
        double xPt,
        double yPt,
        double widthPt,
        double heightPt,
        double cornerRadiusPt,
        string? fillColorHex,
        string? strokeColorHex,
        double strokeWidthPt,
        double opacity);

    /// <summary>繪製線段（可選終點箭頭）。</summary>
    void DrawLine(
        double x1Pt,
        double y1Pt,
        double x2Pt,
        double y2Pt,
        string colorHex,
        double widthPt,
        bool hasArrowHead);

    /// <summary>繪製已編碼點陣影像於指定目標框。</summary>
    void DrawImage(
        ReadOnlySpan<byte> encodedImageBytes,
        string mimeType,
        double xPt,
        double yPt,
        double widthPt,
        double heightPt,
        double opacity);

    /// <summary>繪製含字體樣式、角度與透明度的文字執行項。</summary>
    void DrawText(PdfRenderTextRun run);

    /// <summary>繪製任意向量路徑（貝茲曲線、多邊形與複合輪廓）。</summary>
    void DrawPath(PdfRenderPath path) { }
}
