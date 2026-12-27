using System.Runtime.CompilerServices;
using System.Threading;
using Morion.Document.Media;
using Morion.Document.Pdf.Rendering;

[assembly: Morion.Graphics.MorionPluginInitializer(
    typeof(Morion.Document.Graphics.MorionDocumentGraphicsBootstrap),
    nameof(Morion.Document.Graphics.MorionDocumentGraphicsBootstrap.RegisterIfUnset),
    100)]

namespace Morion.Document.Graphics;

/// <summary>
/// <c>Morion.Document.Graphics</c> 顯式與自動啟動註冊入口（零反射、完全相容 NativeAOT）。
/// 透過 <c>Morion.Graphics.SourceGen</c> 編譯期探索與 <see cref="ModuleInitializerAttribute"/> 自動呼叫
/// <see cref="RegisterIfUnset"/> 註冊預設 <c>Morion.Graphics</c> 實作，絕不覆寫使用者自訂提供者；
/// 並允許呼叫端隨時以自訂介面實作抽換影像編解碼器、點陣特效處理器與 PDF 頁面光柵化器。
/// </summary>
public static class MorionDocumentGraphicsBootstrap
{
    private static IPdfPageRasterizer? _pageRasterizer = MorionPdfRasterizer.Default;

    /// <summary>
    /// 取得或設定 <see cref="PdfGraphics"/> 使用的 PDF 頁面光柵化器（預設為 <see cref="MorionPdfRasterizer.Default"/>）。
    /// </summary>
    public static IPdfPageRasterizer PageRasterizer
    {
        get => Volatile.Read(ref _pageRasterizer) ?? MorionPdfRasterizer.Default;
        set => Volatile.Write(ref _pageRasterizer, value ?? MorionPdfRasterizer.Default);
    }

#pragma warning disable CA2255 // Opt-in bridge assembly intentionally registers default Morion.Graphics providers on load.
    [ModuleInitializer]
    internal static void AutoInitialize() => RegisterIfUnset();
#pragma warning restore CA2255

    /// <summary>
    /// 僅當對應槽位尚未註冊時，填入預設 <c>Morion.Graphics</c> 實作（供編譯期自動探索與組件載入使用，絕不覆寫自訂提供者）。
    /// </summary>
    public static void RegisterIfUnset()
    {
        DocumentGraphicsRegistry.RegisterIfUnset(
            MorionGraphicsImageCodecProvider.Default,
            MorionGraphicsImageEffectProvider.Default);
        DocumentGraphicsRegistry.RegisterSvgRasterizerIfUnset(MorionSvgRasterizerProvider.Default);
        Interlocked.CompareExchange(ref _pageRasterizer, MorionPdfRasterizer.Default, null);
    }

    /// <summary>
    /// 註冊或抽換影像編解碼器、影像特效處理器、PDF 頁面光柵化器與 SVG 轉 PNG 光柵化器；
    /// 傳入 <see langword="null"/> 的項目將自動使用預設 <c>Morion.Graphics</c> 實作。
    /// </summary>
    /// <param name="imageCodec">自訂影像編解碼器，或 <see langword="null"/> 使用 <see cref="MorionGraphicsImageCodecProvider.Default"/>。</param>
    /// <param name="imageEffects">自訂影像特效處理器，或 <see langword="null"/> 使用 <see cref="MorionGraphicsImageEffectProvider.Default"/>。</param>
    /// <param name="pageRasterizer">自訂 PDF 頁面光柵化器，或 <see langword="null"/> 使用 <see cref="MorionPdfRasterizer.Default"/>。</param>
    /// <param name="svgRasterizer">自訂 SVG 光柵化器，或 <see langword="null"/> 使用 <see cref="MorionSvgRasterizerProvider.Default"/>。</param>
    public static void Register(
        IDocumentImageCodecProvider? imageCodec = null,
        IDocumentImageEffectProvider? imageEffects = null,
        IPdfPageRasterizer? pageRasterizer = null,
        IDocumentSvgRasterizerProvider? svgRasterizer = null)
    {
        DocumentGraphicsRegistry.Register(
            imageCodec ?? MorionGraphicsImageCodecProvider.Default,
            imageEffects ?? MorionGraphicsImageEffectProvider.Default);
        DocumentGraphicsRegistry.RegisterSvgRasterizer(svgRasterizer ?? MorionSvgRasterizerProvider.Default);
        Volatile.Write(ref _pageRasterizer, pageRasterizer ?? MorionPdfRasterizer.Default);
    }

    /// <summary>將影像編解碼器、影像特效處理器與 PDF 頁面光柵化器全部還原為預設 <c>Morion.Graphics</c> 實作。</summary>
    public static void ResetToDefaults() => Register();
}
