using System;
using Morion.Document.Media;
using Morion.Graphics.Effects;
using Morion.Graphics.Imaging;
using GfxColorTonePreset = Morion.Graphics.Effects.ImageColorTonePreset;
using GfxEdgeFadeDirection = Morion.Graphics.Effects.ImageEdgeFadeDirection;
using GfxGradientOverlayStyle = Morion.Graphics.Effects.ImageGradientOverlayStyle;
using GfxImageBlendPreset = Morion.Graphics.Effects.ImageBlendPreset;
using GfxRoughEdgeStyle = Morion.Graphics.Effects.ImageRoughEdgeStyle;
using GfxShapeMask = Morion.Graphics.Effects.ImageShapeMask;

namespace Morion.Document.Graphics;

/// <summary>
/// 預設以純託管 <c>Morion.Graphics.Effects.ImageEffectProcessor</c> 實作之 <see cref="IDocumentImageEffectProvider"/>，
/// 提供幾何裁切遮罩、手撕／水彩邊緣、柔和聚焦、外發光、柔陰影、色調與雙色漸層處理。
/// </summary>
public sealed class MorionGraphicsImageEffectProvider : IDocumentImageEffectProvider
{
    /// <summary>取得預設共用的 <see cref="MorionGraphicsImageEffectProvider"/> 單例。</summary>
    public static MorionGraphicsImageEffectProvider Default { get; } = new();

    /// <summary>判斷輸入編碼影像是否可由 <c>Morion.Graphics</c> 解碼並套用點陣特效。</summary>
    /// <param name="sourceImageBytes">原始編碼影像位元組。</param>
    /// <returns>支援解碼與特效處理時回傳 <see langword="true"/>，否則回傳 <see langword="false"/>。</returns>
    public bool CanProcess(ReadOnlySpan<byte> sourceImageBytes) =>
        !sourceImageBytes.IsEmpty && ImageCodec.TryDecode(sourceImageBytes, out _, out _);

    /// <summary>將 <see cref="DocumentImageEffectOptions"/> 映射至 <c>Morion.Graphics</c> 並套用點陣視覺特效。</summary>
    /// <param name="sourceImageBytes">原始編碼影像位元組。</param>
    /// <param name="options">已驗證之有效特效選項。</param>
    /// <returns>處理後的 RGBA PNG 位元組，或於無有效變更／不支援格式時回傳原資料。</returns>
    public byte[] Apply(byte[] sourceImageBytes, DocumentImageEffectOptions options)
    {
        ArgumentNullException.ThrowIfNull(sourceImageBytes);
        ArgumentNullException.ThrowIfNull(options);

        if (!options.IsValid(out string? violation))
        {
            throw new ArgumentException(violation, nameof(options));
        }

        DocumentImageEffectOptions eff = options.ResolveEffective();
        if (!eff.HasAnyEffect ||
            sourceImageBytes.Length == 0 ||
            !ImageCodec.TryDecode(sourceImageBytes, out RgbaImage? decoded, out _))
        {
            return sourceImageBytes;
        }

        var gfxOpts = new ImageEffectOptions
        {
            Preset = GfxImageBlendPreset.None,
            FadeDirection = (GfxEdgeFadeDirection)(int)eff.FadeDirection,
            FadeDepth = eff.FadeDepth,
            FadeSoftness = eff.FadeSoftness,
            SoftEdgePx = eff.SoftEdgePx,
            SoftFocusBlurPx = eff.SoftFocusBlurPx,
            SoftFocusEdgeOnly = eff.SoftFocusEdgeOnly,
            RoughEdgeStyle = (GfxRoughEdgeStyle)(int)eff.RoughEdgeStyle,
            RoughEdgeAmplitudePx = eff.RoughEdgeAmplitudePx,
            RoughEdgeFrequency = eff.RoughEdgeFrequency,
            NoiseSeed = eff.NoiseSeed,
            ShapeMask = (GfxShapeMask)(int)eff.ShapeMask,
            CornerRadiusRatio = eff.CornerRadiusRatio,
            Opacity = eff.Opacity,
            TintColorHex = eff.TintColorHex,
            TintStrength = eff.TintStrength,
            BlendBackgroundHex = eff.BlendBackgroundHex,
            DropShadow = eff.DropShadow,
            ShadowOpacity = eff.ShadowOpacity,
            ShadowBlurPx = eff.ShadowBlurPx,
            ShadowOffsetX = Math.Clamp(eff.ShadowOffsetX, -144, 144),
            ShadowOffsetY = Math.Clamp(eff.ShadowOffsetY, -144, 144),
            GlowColorHex = eff.GlowColorHex,
            GlowRadiusPt = eff.GlowRadiusPt,
            GradientOverlayStyle = (GfxGradientOverlayStyle)(int)eff.GradientOverlayStyle,
            GradientStartColorHex = eff.GradientStartColorHex,
            GradientEndColorHex = eff.GradientEndColorHex,
            GradientAngleDegrees = eff.GradientAngleDegrees,
            GradientOpacity = eff.GradientOpacity,
            ColorTonePreset = (GfxColorTonePreset)(int)eff.ColorTonePreset,
            Brightness = eff.Brightness,
            Contrast = eff.Contrast,
            Saturation = eff.Saturation
        };

        RgbaImage processed = ImageEffectProcessor.Apply(decoded, gfxOpts);
        if (ReferenceEquals(processed, decoded))
        {
            return sourceImageBytes;
        }

        return ImageCodec.EncodePng(processed.Pixels, processed.Width, processed.Height);
    }
}
