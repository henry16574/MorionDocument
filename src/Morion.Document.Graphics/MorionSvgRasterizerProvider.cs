using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using Morion.Document.Media;
using Morion.Graphics;
using Morion.Graphics.Drawing;
using Morion.Graphics.Imaging;
using Morion.Graphics.Typography;
using Morion.Graphics.Vectors;

namespace Morion.Document.Graphics;

/// <summary>
/// Pure-managed <see cref="IDocumentSvgRasterizerProvider"/> backed directly by <see cref="SvgDocument"/>,
/// <see cref="SvgDocumentRenderer"/>, and pooled <c>Morion.Graphics</c> surfaces so Office SVG fallback PNGs
/// preserve true transparency, aspect ratio, and vector diagram content without PDF round-trip overhead.
/// </summary>
public sealed class MorionSvgRasterizerProvider : IDocumentSvgRasterizerProvider
{
    private const int MaxFallbackEdgePx = 2048;

    /// <summary>Gets the shared default <see cref="MorionSvgRasterizerProvider"/> instance.</summary>
    public static MorionSvgRasterizerProvider Default { get; } = new();

    /// <inheritdoc />
    public bool TryRasterizeToPng(ReadOnlySpan<byte> svgBytes, int widthPx, int heightPx, [NotNullWhen(true)] out byte[]? pngBytes)
    {
        pngBytes = null;
        if (svgBytes.IsEmpty || widthPx <= 0 || heightPx <= 0)
        {
            return false;
        }

        if (!SvgSpanSanitizer.TryExtractSafeSvgMarkupSpan(svgBytes, out ReadOnlySpan<byte> cleanUtf8))
        {
            return false;
        }

        try
        {
            int maxRequested = Math.Max(widthPx, heightPx);
            double scale = maxRequested > MaxFallbackEdgePx
                ? (double)MaxFallbackEdgePx / maxRequested
                : 1.0;
            int targetW = Math.Max(1, (int)Math.Round(widthPx * scale));
            int targetH = Math.Max(1, (int)Math.Round(heightPx * scale));
            int byteLen = GraphicsRenderWorkspacePool.ValidateAndComputeByteLength(targetW, targetH);

            SvgDocument svgDoc = SvgDocument.Parse(Encoding.UTF8.GetString(cleanUtf8));
            NormalizeSvgTextNodes(svgDoc.Root, inheritedFontSize: 16f, inheritedFontFamily: "Segoe UI", inheritedWeight: 400);

            using WorkspaceLease lease = GraphicsRenderWorkspacePool.RentSvg(targetW, targetH);
            var canvas = new FrameCanvas(lease.Buffer);
            try
            {
                canvas.Clear(Color.Transparent);
                SvgDocumentRenderer.Render(svgDoc, ref canvas, new RectF(0f, 0f, targetW, targetH));
            }
            finally
            {
                canvas.Dispose();
            }

            lease.Backend.Submit(lease.Buffer);

            IDocumentImageCodecProvider? registeredCodec = DocumentGraphicsRegistry.ImageCodecProvider;
            if (registeredCodec is null or MorionGraphicsImageCodecProvider)
            {
                byte[] rentedRgba = ArrayPool<byte>.Shared.Rent(byteLen);
                try
                {
                    Span<byte> rgbaSpan = rentedRgba.AsSpan(0, byteLen);
                    if (!lease.Backend.TryCopyRgba(rgbaSpan))
                    {
                        return false;
                    }

                    lease.PngWriter.Reset();
                    PngCodec.Encode(rgbaSpan, targetW, targetH, lease.PngWriter, CompressionLevel.Fastest);
                    pngBytes = lease.PngWriter.ToArray();
                    return pngBytes.Length > 0;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rentedRgba);
                }
            }

            byte[] customRgba = GC.AllocateUninitializedArray<byte>(byteLen);
            if (!lease.Backend.TryCopyRgba(customRgba))
            {
                return false;
            }

            bool hasAlpha = RgbaImage.HasAnyNonOpaqueAlpha(customRgba, targetW, targetH);
            pngBytes = registeredCodec.EncodePng(new DocumentRgbaImage(targetW, targetH, customRgba, hasAlpha));
            return pngBytes.Length > 0;
        }
        catch (Exception)
        {
            pngBytes = null;
            return false;
        }
    }

    internal static void NormalizeSvgTextNodes(
        SvgElementNode node,
        float inheritedFontSize,
        string inheritedFontFamily,
        int inheritedWeight)
    {
        bool isText = node.Tag.Equals("text", StringComparison.OrdinalIgnoreCase);
        List<SvgElementNode> children = node.Children;
        if (!isText && children.Count == 0)
        {
            return;
        }

        float fontSize = inheritedFontSize;
        string fontFamily = inheritedFontFamily;
        int weight = inheritedWeight;
        if (node.Attributes.Count > 0 || node.InlineStyles.Count > 0)
        {
            fontSize = ResolveFontSize(node, inheritedFontSize);
            fontFamily = ResolveAndNormalizeFontFamily(node, inheritedFontFamily);
            weight = ResolveFontWeight(node, inheritedWeight);
        }

        if (isText)
        {
            AlignSingleTextNode(node, fontSize, fontFamily, weight);
            return;
        }

        for (int i = 0; i < children.Count; i++)
        {
            SvgElementNode child = children[i];
            if (child.Tag.Equals("text", StringComparison.OrdinalIgnoreCase) && HasTspanChild(child))
            {
                float textFontSize = ResolveFontSize(child, fontSize);
                string textFontFamily = ResolveAndNormalizeFontFamily(child, fontFamily);
                int textWeight = ResolveFontWeight(child, weight);

                List<SvgElementNode> expanded = ExpandTextWithTspans(child, textFontSize, textFontFamily, textWeight);
                children.RemoveAt(i);
                if (expanded.Count > 0)
                {
                    children.InsertRange(i, expanded);
                    i += expanded.Count - 1;
                }
                else
                {
                    i--;
                }

                continue;
            }

            NormalizeSvgTextNodes(child, fontSize, fontFamily, weight);
        }
    }

    private static bool HasTspanChild(SvgElementNode textNode)
    {
        for (int i = 0; i < textNode.Children.Count; i++)
        {
            if (textNode.Children[i].Tag.Equals("tspan", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static List<SvgElementNode> ExpandTextWithTspans(
        SvgElementNode textNode,
        float textFontSize,
        string textFontFamily,
        int textWeight)
    {
        var expanded = new List<SvgElementNode>(textNode.Children.Count + 1);
        float baseX = TryGetFloatAttribute(textNode, "x", 0f);
        float curX = baseX;
        float curY = TryGetFloatAttribute(textNode, "y", textFontSize);

        if (!string.IsNullOrWhiteSpace(textNode.TextContent))
        {
            var leadingNode = new SvgElementNode
            {
                Tag = "text",
                TextContent = textNode.TextContent
            };
            CopyAttributesAndStyles(textNode, leadingNode);
            leadingNode.Attributes["x"] = curX.ToString(CultureInfo.InvariantCulture);
            leadingNode.Attributes["y"] = curY.ToString(CultureInfo.InvariantCulture);

            string leadTrimmed = textNode.TextContent.Trim();
            var leadStyle = new TextStyle(textFontFamily, textFontSize, Color.Black, textWeight);
            curX += TextLayoutEngine.MeasureText(leadTrimmed.AsSpan(), in leadStyle).Width;
            if (char.IsWhiteSpace(textNode.TextContent[^1]))
            {
                curX += textFontSize * 0.28f;
            }

            AlignSingleTextNode(leadingNode, textFontSize, textFontFamily, textWeight);
            expanded.Add(leadingNode);
        }

        for (int i = 0; i < textNode.Children.Count; i++)
        {
            SvgElementNode tspan = textNode.Children[i];
            if (!tspan.Tag.Equals("tspan", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(tspan.TextContent))
            {
                continue;
            }

            var lineNode = new SvgElementNode
            {
                Tag = "text",
                TextContent = tspan.TextContent
            };
            CopyAttributesAndStyles(textNode, lineNode);
            CopyAttributesAndStyles(tspan, lineNode);

            float spanFontSize = ResolveFontSize(lineNode, textFontSize);
            string spanFontFamily = ResolveAndNormalizeFontFamily(lineNode, textFontFamily);
            int spanWeight = ResolveFontWeight(lineNode, textWeight);

            bool hasExplicitY = TryGetExplicitFloatAttribute(tspan, "y", out float explicitY);
            float dy = hasExplicitY ? 0f : TryGetFloatAttribute(tspan, "dy", 0f);
            if (hasExplicitY)
            {
                curY = explicitY;
            }
            else
            {
                curY += dy;
            }

            if (TryGetExplicitFloatAttribute(tspan, "x", out float explicitX))
            {
                curX = explicitX;
            }
            else if (hasExplicitY || MathF.Abs(dy) > 1e-3f)
            {
                curX = baseX;
            }

            curX += TryGetFloatAttribute(tspan, "dx", 0f);

            lineNode.Attributes["x"] = curX.ToString(CultureInfo.InvariantCulture);
            lineNode.Attributes["y"] = curY.ToString(CultureInfo.InvariantCulture);
            lineNode.Attributes.Remove("dx");
            lineNode.Attributes.Remove("dy");

            string spanTrimmed = tspan.TextContent.Trim();
            var spanStyle = new TextStyle(spanFontFamily, spanFontSize, Color.Black, spanWeight);
            curX += TextLayoutEngine.MeasureText(spanTrimmed.AsSpan(), in spanStyle).Width;
            if (char.IsWhiteSpace(tspan.TextContent[^1]))
            {
                curX += spanFontSize * 0.28f;
            }

            AlignSingleTextNode(lineNode, spanFontSize, spanFontFamily, spanWeight);
            expanded.Add(lineNode);
        }

        return expanded;
    }

    private static void CopyAttributesAndStyles(SvgElementNode source, SvgElementNode target)
    {
        foreach (KeyValuePair<string, string> pair in source.Attributes)
        {
            target.Attributes[pair.Key] = pair.Value;
        }

        foreach (KeyValuePair<string, string> pair in source.InlineStyles)
        {
            target.InlineStyles[pair.Key] = pair.Value;
        }
    }

    private static float ResolveFontSize(SvgElementNode node, float inheritedFontSize) =>
        TryGetStyleOrAttribute(node, "font-size", out string? fsRaw) &&
        float.TryParse(TrimPxSuffix(fsRaw), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedFs) &&
        parsedFs > 0f
            ? parsedFs
            : inheritedFontSize;

    private static string ResolveAndNormalizeFontFamily(SvgElementNode node, string inheritedFontFamily)
    {
        if (TryGetStyleOrAttribute(node, "font-family", out string? ffRaw) && !string.IsNullOrWhiteSpace(ffRaw))
        {
            string normalized = NormalizeGenericFontFamily(ffRaw);
            node.Attributes["font-family"] = normalized;
            if (node.InlineStyles.ContainsKey("font-family"))
            {
                node.InlineStyles["font-family"] = normalized;
            }

            return normalized;
        }

        return inheritedFontFamily;
    }

    private static int ResolveFontWeight(SvgElementNode node, int inheritedWeight) =>
        TryGetStyleOrAttribute(node, "font-weight", out string? fwRaw) && !string.IsNullOrWhiteSpace(fwRaw)
            ? ParseFontWeight(fwRaw, inheritedWeight)
            : inheritedWeight;

    private static void AlignSingleTextNode(SvgElementNode textNode, float fontSize, string fontFamily, int weight)
    {
        if (string.IsNullOrWhiteSpace(textNode.TextContent))
        {
            return;
        }

        if (!textNode.Attributes.TryGetValue("font-family", out string? existingFf) ||
            !string.Equals(existingFf, fontFamily, StringComparison.Ordinal))
        {
            textNode.Attributes["font-family"] = fontFamily;
        }

        if (textNode.InlineStyles.TryGetValue("font-family", out string? existingStyleFf) &&
            !string.Equals(existingStyleFf, fontFamily, StringComparison.Ordinal))
        {
            textNode.InlineStyles["font-family"] = fontFamily;
        }

        string trimmed = textNode.TextContent.Trim();

        if (TryGetStyleOrAttribute(textNode, "dominant-baseline", out string? domBase) ||
            TryGetStyleOrAttribute(textNode, "alignment-baseline", out domBase))
        {
            if (string.Equals(domBase, "central", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(domBase, "middle", StringComparison.OrdinalIgnoreCase))
            {
                float ty = TryGetFloatAttribute(textNode, "y", fontSize);
                textNode.Attributes["y"] = (ty + (fontSize * 0.35f)).ToString(CultureInfo.InvariantCulture);
            }
        }

        if (TryGetStyleOrAttribute(textNode, "text-anchor", out string? anchor) &&
            (string.Equals(anchor, "middle", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(anchor, "end", StringComparison.OrdinalIgnoreCase)))
        {
            float tx = TryGetFloatAttribute(textNode, "x", 0f);
            var style = new TextStyle(fontFamily, fontSize, Color.Black, weight);
            float measuredW = TextLayoutEngine.MeasureText(trimmed.AsSpan(), in style).Width;
            float adjustedX = string.Equals(anchor, "middle", StringComparison.OrdinalIgnoreCase)
                ? tx - (measuredW * 0.5f)
                : tx - measuredW;
            textNode.Attributes["x"] = adjustedX.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static bool TryGetExplicitFloatAttribute(SvgElementNode node, string name, out float value)
    {
        if (node.Attributes.TryGetValue(name, out string? raw) &&
            float.TryParse(TrimPxSuffix(raw), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        value = 0f;
        return false;
    }

    private static bool TryGetStyleOrAttribute(SvgElementNode node, string name, [NotNullWhen(true)] out string? value)
    {
        if (node.InlineStyles.TryGetValue(name, out value) && !string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (node.Attributes.TryGetValue(name, out value) && !string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        value = null;
        return false;
    }

    private static float TryGetFloatAttribute(SvgElementNode node, string name, float fallback) =>
        node.Attributes.TryGetValue(name, out string? raw) &&
        float.TryParse(TrimPxSuffix(raw), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
            ? v
            : fallback;

    private static ReadOnlySpan<char> TrimPxSuffix(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return ReadOnlySpan<char>.Empty;
        }

        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        return span.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? span[..^2].TrimEnd() : span;
    }

    private static string NormalizeGenericFontFamily(string rawFamily)
    {
        ReadOnlySpan<char> span = rawFamily.AsSpan().Trim().Trim("'\"");
        if (span.Equals("sans-serif", StringComparison.OrdinalIgnoreCase) ||
            span.Equals("system-ui", StringComparison.OrdinalIgnoreCase) ||
            span.Equals("ui-sans-serif", StringComparison.OrdinalIgnoreCase))
        {
            return "Segoe UI";
        }

        if (span.Equals("monospace", StringComparison.OrdinalIgnoreCase) ||
            span.Equals("ui-monospace", StringComparison.OrdinalIgnoreCase))
        {
            return "Consolas";
        }

        if (span.Equals("serif", StringComparison.OrdinalIgnoreCase) ||
            span.Equals("ui-serif", StringComparison.OrdinalIgnoreCase))
        {
            return "Times New Roman";
        }

        return rawFamily;
    }

    private static int ParseFontWeight(string rawWeight, int fallback)
    {
        ReadOnlySpan<char> span = rawWeight.AsSpan().Trim();
        if (span.Equals("bold", StringComparison.OrdinalIgnoreCase) ||
            span.Equals("bolder", StringComparison.OrdinalIgnoreCase))
        {
            return 700;
        }

        if (span.Equals("normal", StringComparison.OrdinalIgnoreCase))
        {
            return 400;
        }

        return int.TryParse(span, NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)
            ? Math.Clamp(w, 100, 900)
            : fallback;
    }
}
