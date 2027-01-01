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
    private const int MaxTspanNestingDepth = 32;

    private readonly record struct CascadedProperty(string Value, bool FromStyleOrCss);

    private struct TspanFlowState
    {
        public float BaseX;
        public float CurX;
        public float CurY;
        public int LineStartIdx;
        public float LineStartX;
        public string? LineAnchor;
    }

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
            NormalizeSvgTextNodes(svgDoc.Root, inheritedFontSize: 16f, inheritedFontFamily: "Segoe UI", inheritedWeight: 400, cssRules: svgDoc.CssRules);

            using WorkspaceLease lease = GraphicsRenderWorkspacePool.RentSvg(targetW, targetH);
            try
            {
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
                            lease.MarkFaulted();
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
                    lease.MarkFaulted();
                    return false;
                }

                bool hasAlpha = RgbaImage.HasAnyNonOpaqueAlpha(customRgba, targetW, targetH);
                pngBytes = registeredCodec.EncodePng(new DocumentRgbaImage(targetW, targetH, customRgba, hasAlpha));
                return pngBytes.Length > 0;
            }
            catch
            {
                lease.MarkFaulted();
                throw;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
        {
            pngBytes = null;
            return false;
        }
    }

    internal static void NormalizeSvgTextNodes(
        SvgElementNode node,
        float inheritedFontSize,
        string inheritedFontFamily,
        int inheritedWeight,
        string? inheritedTextAnchor = null,
        string? inheritedBaseline = null,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules = null)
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
        string? textAnchor = inheritedTextAnchor;
        string? baseline = inheritedBaseline;
        bool hasCssCandidate = cssRules is { Count: > 0 } &&
            (!string.IsNullOrWhiteSpace(node.Id) || cssRules.ContainsKey(node.Tag) || node.Attributes.ContainsKey("class"));
        if (node.Attributes.Count > 0 || node.InlineStyles.Count > 0 || hasCssCandidate)
        {
            fontSize = ResolveFontSize(node, inheritedFontSize, cssRules);
            fontFamily = ResolveAndNormalizeFontFamily(node, inheritedFontFamily, cssRules);
            weight = ResolveFontWeight(node, inheritedWeight, cssRules);
            textAnchor = ResolveTextAnchor(node, inheritedTextAnchor, cssRules);
            baseline = ResolveBaseline(node, inheritedBaseline, cssRules);
        }

        if (isText)
        {
            AlignSingleTextNode(node, fontSize, fontFamily, weight, textAnchor, baseline, cssRules, applyAnchor: true);
            return;
        }

        for (int i = 0; i < children.Count; i++)
        {
            SvgElementNode child = children[i];
            if (child.Tag.Equals("text", StringComparison.OrdinalIgnoreCase) && HasTspanChild(child))
            {
                float textFontSize = ResolveFontSize(child, fontSize, cssRules);
                string textFontFamily = ResolveAndNormalizeFontFamily(child, fontFamily, cssRules);
                int textWeight = ResolveFontWeight(child, weight, cssRules);
                string? childAnchor = ResolveTextAnchor(child, textAnchor, cssRules);
                string? childBaseline = ResolveBaseline(child, baseline, cssRules);

                List<SvgElementNode> expanded = ExpandTextWithTspans(
                    child, textFontSize, textFontFamily, textWeight, childAnchor, childBaseline, cssRules);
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

            NormalizeSvgTextNodes(child, fontSize, fontFamily, weight, textAnchor, baseline, cssRules);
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
        int textWeight,
        string? textAnchor,
        string? textBaseline,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules)
    {
        var expanded = new List<SvgElementNode>(textNode.Children.Count + 1);
        float baseX = TryGetLengthAttribute(textNode, "x", textFontSize, 0f);
        var state = new TspanFlowState
        {
            BaseX = baseX,
            CurX = baseX,
            CurY = TryGetLengthAttribute(textNode, "y", textFontSize, textFontSize),
            LineStartIdx = 0,
            LineStartX = baseX,
            LineAnchor = textAnchor
        };

        var textStyleMap = new Dictionary<string, CascadedProperty>(StringComparer.OrdinalIgnoreCase);
        ApplyNodeCascadedProperties(textNode, textStyleMap, cssRules);

        if (!string.IsNullOrWhiteSpace(textNode.TextContent))
        {
            EmitExpandedTextRun(
                textNode.TextContent,
                textStyleMap,
                textFontSize,
                textFontFamily,
                textWeight,
                textAnchor,
                textBaseline,
                cssRules,
                expanded,
                ref state);
        }

        for (int i = 0; i < textNode.Children.Count; i++)
        {
            SvgElementNode tspan = textNode.Children[i];
            if (!tspan.Tag.Equals("tspan", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ExpandTspanNode(
                tspan,
                textStyleMap,
                textFontSize,
                textFontFamily,
                textWeight,
                textAnchor,
                textBaseline,
                cssRules,
                expanded,
                ref state,
                depth: 0);
        }

        ApplyAnchorToLineGroup(expanded, state.LineStartIdx, state.CurX - state.LineStartX, state.LineAnchor);
        return expanded;
    }

    private static void ExpandTspanNode(
        SvgElementNode tspan,
        Dictionary<string, CascadedProperty> parentStyleMap,
        float parentFontSize,
        string parentFontFamily,
        int parentWeight,
        string? parentAnchor,
        string? parentBaseline,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules,
        List<SvgElementNode> expanded,
        ref TspanFlowState state,
        int depth)
    {
        if (depth > MaxTspanNestingDepth)
        {
            return;
        }

        var spanStyleMap = new Dictionary<string, CascadedProperty>(parentStyleMap, StringComparer.OrdinalIgnoreCase);
        ApplyNodeCascadedProperties(tspan, spanStyleMap, cssRules);

        float spanFontSize = ResolveFontSize(tspan, parentFontSize, cssRules);
        string spanFontFamily = ResolveCascadedFontFamily(tspan, parentFontFamily, cssRules);
        int spanWeight = ResolveFontWeight(tspan, parentWeight, cssRules);
        string? spanAnchor = ResolveTextAnchor(tspan, parentAnchor, cssRules);
        string? spanBaseline = ResolveBaseline(tspan, parentBaseline, cssRules);

        bool hasExplicitY = TryGetExplicitLengthAttribute(tspan, "y", spanFontSize, out float explicitY);
        float dy = hasExplicitY ? 0f : TryGetLengthAttribute(tspan, "dy", spanFontSize, 0f);
        bool hasExplicitX = TryGetExplicitLengthAttribute(tspan, "x", spanFontSize, out float explicitX);
        float dx = TryGetLengthAttribute(tspan, "dx", spanFontSize, 0f);
        bool startsNewChunk = hasExplicitX || hasExplicitY || MathF.Abs(dy) > 1e-3f;

        if (startsNewChunk)
        {
            ApplyAnchorToLineGroup(expanded, state.LineStartIdx, state.CurX - state.LineStartX, state.LineAnchor);
            state.LineStartIdx = expanded.Count;
            if (hasExplicitY)
            {
                state.CurY = explicitY;
            }
            else
            {
                state.CurY += dy;
            }

            if (hasExplicitX)
            {
                state.CurX = explicitX;
            }
            else if (hasExplicitY || MathF.Abs(dy) > 1e-3f)
            {
                state.CurX = state.BaseX;
            }

            state.CurX += dx;
            state.LineStartX = state.CurX;
            state.LineAnchor = spanAnchor;
        }
        else
        {
            state.CurX += dx;
        }

        if (!string.IsNullOrWhiteSpace(tspan.TextContent))
        {
            EmitExpandedTextRun(
                tspan.TextContent,
                spanStyleMap,
                spanFontSize,
                spanFontFamily,
                spanWeight,
                spanAnchor,
                spanBaseline,
                cssRules,
                expanded,
                ref state);
        }

        if (tspan.Children.Count == 0 || depth >= MaxTspanNestingDepth)
        {
            return;
        }

        for (int i = 0; i < tspan.Children.Count; i++)
        {
            SvgElementNode nested = tspan.Children[i];
            if (!nested.Tag.Equals("tspan", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ExpandTspanNode(
                nested,
                spanStyleMap,
                spanFontSize,
                spanFontFamily,
                spanWeight,
                spanAnchor,
                spanBaseline,
                cssRules,
                expanded,
                ref state,
                depth + 1);
        }
    }

    private static void EmitExpandedTextRun(
        string textContent,
        Dictionary<string, CascadedProperty> styleMap,
        float fontSize,
        string fontFamily,
        int weight,
        string? textAnchor,
        string? baseline,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules,
        List<SvgElementNode> expanded,
        ref TspanFlowState state)
    {
        var lineNode = new SvgElementNode
        {
            Tag = "text",
            TextContent = textContent
        };
        MaterializeCascadedProperties(styleMap, lineNode, cssRules);
        lineNode.Attributes["x"] = state.CurX.ToString(CultureInfo.InvariantCulture);
        lineNode.Attributes["y"] = state.CurY.ToString(CultureInfo.InvariantCulture);

        string trimmed = textContent.Trim();
        var textStyle = new TextStyle(fontFamily, fontSize, Color.Black, weight);
        state.CurX += TextLayoutEngine.MeasureText(trimmed.AsSpan(), in textStyle).Width;
        if (char.IsWhiteSpace(textContent[^1]))
        {
            state.CurX += fontSize * 0.28f;
        }

        AlignSingleTextNode(lineNode, fontSize, fontFamily, weight, textAnchor, baseline, cssRules, applyAnchor: false);
        expanded.Add(lineNode);
    }

    private static void ApplyAnchorToLineGroup(List<SvgElementNode> nodes, int startIdx, float totalWidth, string? anchor)
    {
        if (startIdx >= nodes.Count || !float.IsFinite(totalWidth) || totalWidth <= 0f || string.IsNullOrWhiteSpace(anchor))
        {
            return;
        }

        float deltaX;
        if (string.Equals(anchor, "middle", StringComparison.OrdinalIgnoreCase))
        {
            deltaX = -totalWidth * 0.5f;
        }
        else if (string.Equals(anchor, "end", StringComparison.OrdinalIgnoreCase))
        {
            deltaX = -totalWidth;
        }
        else
        {
            return;
        }

        for (int i = startIdx; i < nodes.Count; i++)
        {
            float existingX = TryGetLengthAttribute(nodes[i], "x", currentFontSize: 16f, fallback: 0f);
            nodes[i].Attributes["x"] = (existingX + deltaX).ToString(CultureInfo.InvariantCulture);
        }
    }

    private static void ApplyNodeCascadedProperties(
        SvgElementNode node,
        Dictionary<string, CascadedProperty> target,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules)
    {
        // CSS/SVG specificity for a single element: presentation attribute < tag < .class < #id < inline style.
        // Any declaration on a child element overrides inherited declarations from ancestor elements.
        foreach (KeyValuePair<string, string> pair in node.Attributes)
        {
            if (string.IsNullOrWhiteSpace(pair.Value) || IsExcludedFlattenedAttribute(pair.Key))
            {
                continue;
            }

            target[pair.Key] = new CascadedProperty(pair.Value, FromStyleOrCss: false);
        }

        if (cssRules is { Count: > 0 })
        {
            if (cssRules.TryGetValue(node.Tag, out Dictionary<string, string>? tagMap))
            {
                ApplyStyleDictionary(tagMap, target);
            }

            if (node.Attributes.TryGetValue("class", out string? clsAttr) && !string.IsNullOrWhiteSpace(clsAttr))
            {
                ReadOnlySpan<char> clsSpan = clsAttr.AsSpan();
                foreach (Range range in clsSpan.SplitAny(" \t\r\n"))
                {
                    ReadOnlySpan<char> token = clsSpan[range].Trim();
                    if (token.IsEmpty)
                    {
                        continue;
                    }

                    if (cssRules.TryGetValue("." + token.ToString(), out Dictionary<string, string>? clsMap))
                    {
                        ApplyStyleDictionary(clsMap, target);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(node.Id) &&
                cssRules.TryGetValue("#" + node.Id.Trim(), out Dictionary<string, string>? idMap))
            {
                ApplyStyleDictionary(idMap, target);
            }
        }

        ApplyStyleDictionary(node.InlineStyles, target);
    }

    private static void ApplyStyleDictionary(
        Dictionary<string, string> source,
        Dictionary<string, CascadedProperty> target)
    {
        foreach (KeyValuePair<string, string> pair in source)
        {
            if (string.IsNullOrWhiteSpace(pair.Value) || IsExcludedFlattenedAttribute(pair.Key))
            {
                continue;
            }

            target[pair.Key] = new CascadedProperty(pair.Value, FromStyleOrCss: true);
        }
    }

    private static void MaterializeCascadedProperties(
        Dictionary<string, CascadedProperty> properties,
        SvgElementNode target,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules)
    {
        Dictionary<string, string>? textTagCss = cssRules is { Count: > 0 } &&
            cssRules.TryGetValue("text", out Dictionary<string, string>? map)
            ? map
            : null;

        foreach (KeyValuePair<string, CascadedProperty> pair in properties)
        {
            target.Attributes[pair.Key] = pair.Value.Value;
            if (pair.Value.FromStyleOrCss || (textTagCss is not null && textTagCss.ContainsKey(pair.Key)))
            {
                target.InlineStyles[pair.Key] = pair.Value.Value;
            }
        }
    }

    private static bool IsExcludedFlattenedAttribute(string name) =>
        name.Equals("x", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("y", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("dx", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("dy", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("id", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("class", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("style", StringComparison.OrdinalIgnoreCase);

    private static float ResolveFontSize(
        SvgElementNode node,
        float inheritedFontSize,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules) =>
        TryGetStyleOrAttribute(node, "font-size", cssRules, out string? fsRaw) &&
        TryParseSvgLength(fsRaw, currentFontSize: inheritedFontSize, percentageBasis: inheritedFontSize, out float parsedFs) &&
        parsedFs > 0f &&
        float.IsFinite(parsedFs)
            ? parsedFs
            : inheritedFontSize;

    private static string ResolveCascadedFontFamily(
        SvgElementNode node,
        string inheritedFontFamily,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules) =>
        TryGetStyleOrAttribute(node, "font-family", cssRules, out string? ffRaw) && !string.IsNullOrWhiteSpace(ffRaw)
            ? NormalizeGenericFontFamily(ffRaw)
            : inheritedFontFamily;

    private static string ResolveAndNormalizeFontFamily(
        SvgElementNode node,
        string inheritedFontFamily,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules)
    {
        if (TryGetStyleOrAttribute(node, "font-family", cssRules, out string? ffRaw) && !string.IsNullOrWhiteSpace(ffRaw))
        {
            string normalized = NormalizeGenericFontFamily(ffRaw);
            node.Attributes["font-family"] = normalized;
            if (node.InlineStyles.ContainsKey("font-family") || TryGetCssProperty(node, "font-family", cssRules, out _))
            {
                node.InlineStyles["font-family"] = normalized;
            }

            return normalized;
        }

        return inheritedFontFamily;
    }

    private static int ResolveFontWeight(
        SvgElementNode node,
        int inheritedWeight,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules) =>
        TryGetStyleOrAttribute(node, "font-weight", cssRules, out string? fwRaw) && !string.IsNullOrWhiteSpace(fwRaw)
            ? ParseFontWeight(fwRaw, inheritedWeight)
            : inheritedWeight;

    private static string? ResolveTextAnchor(
        SvgElementNode node,
        string? inheritedTextAnchor,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules) =>
        TryGetStyleOrAttribute(node, "text-anchor", cssRules, out string? anchorRaw) && !string.IsNullOrWhiteSpace(anchorRaw)
            ? anchorRaw.Trim()
            : inheritedTextAnchor;

    private static string? ResolveBaseline(
        SvgElementNode node,
        string? inheritedBaseline,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules)
    {
        if (TryGetStyleOrAttribute(node, "dominant-baseline", cssRules, out string? domBase) && !string.IsNullOrWhiteSpace(domBase))
        {
            return domBase.Trim();
        }

        if (TryGetStyleOrAttribute(node, "alignment-baseline", cssRules, out string? alignBase) && !string.IsNullOrWhiteSpace(alignBase))
        {
            return alignBase.Trim();
        }

        return inheritedBaseline;
    }

    private static void AlignSingleTextNode(
        SvgElementNode textNode,
        float fontSize,
        string fontFamily,
        int weight,
        string? inheritedTextAnchor,
        string? inheritedBaseline,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules,
        bool applyAnchor)
    {
        if (string.IsNullOrWhiteSpace(textNode.TextContent))
        {
            return;
        }

        string fontSizeText = fontSize.ToString(CultureInfo.InvariantCulture);
        textNode.Attributes["font-size"] = fontSizeText;
        if (textNode.InlineStyles.ContainsKey("font-size") || TryGetCssProperty(textNode, "font-size", cssRules, out _))
        {
            textNode.InlineStyles["font-size"] = fontSizeText;
        }

        if (!textNode.Attributes.TryGetValue("font-family", out string? existingFf) ||
            !string.Equals(existingFf, fontFamily, StringComparison.Ordinal))
        {
            textNode.Attributes["font-family"] = fontFamily;
        }

        if (textNode.InlineStyles.TryGetValue("font-family", out string? existingStyleFf))
        {
            if (!string.Equals(existingStyleFf, fontFamily, StringComparison.Ordinal))
            {
                textNode.InlineStyles["font-family"] = fontFamily;
            }
        }
        else if (TryGetCssProperty(textNode, "font-family", cssRules, out _))
        {
            textNode.InlineStyles["font-family"] = fontFamily;
        }

        float tx = TryGetLengthAttribute(textNode, "x", fontSize, 0f);
        float ty = TryGetLengthAttribute(textNode, "y", fontSize, fontSize);
        textNode.Attributes["x"] = tx.ToString(CultureInfo.InvariantCulture);
        textNode.Attributes["y"] = ty.ToString(CultureInfo.InvariantCulture);

        string trimmed = textNode.TextContent.Trim();
        string? domBase = ResolveBaseline(textNode, inheritedBaseline, cssRules);
        if (string.Equals(domBase, "central", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(domBase, "middle", StringComparison.OrdinalIgnoreCase))
        {
            textNode.Attributes["y"] = (ty + (fontSize * 0.35f)).ToString(CultureInfo.InvariantCulture);
        }

        if (applyAnchor)
        {
            string? anchor = ResolveTextAnchor(textNode, inheritedTextAnchor, cssRules);
            if (string.Equals(anchor, "middle", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(anchor, "end", StringComparison.OrdinalIgnoreCase))
            {
                var style = new TextStyle(fontFamily, fontSize, Color.Black, weight);
                float measuredW = TextLayoutEngine.MeasureText(trimmed.AsSpan(), in style).Width;
                float adjustedX = string.Equals(anchor, "middle", StringComparison.OrdinalIgnoreCase)
                    ? tx - (measuredW * 0.5f)
                    : tx - measuredW;
                textNode.Attributes["x"] = adjustedX.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    private static bool TryGetExplicitLengthAttribute(SvgElementNode node, string name, float currentFontSize, out float value)
    {
        if (node.Attributes.TryGetValue(name, out string? raw) &&
            TryParseSvgLength(raw, currentFontSize, percentageBasis: currentFontSize, out value))
        {
            return true;
        }

        value = 0f;
        return false;
    }

    private static bool TryGetStyleOrAttribute(
        SvgElementNode node,
        string name,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules,
        [NotNullWhen(true)] out string? value)
    {
        if (node.InlineStyles.TryGetValue(name, out value) && !string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (TryGetCssProperty(node, name, cssRules, out value))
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

    private static bool TryGetCssProperty(
        SvgElementNode node,
        string name,
        IReadOnlyDictionary<string, Dictionary<string, string>>? cssRules,
        [NotNullWhen(true)] out string? value)
    {
        if (cssRules is { Count: > 0 })
        {
            if (!string.IsNullOrWhiteSpace(node.Id) &&
                cssRules.TryGetValue("#" + node.Id.Trim(), out Dictionary<string, string>? idMap) &&
                idMap.TryGetValue(name, out string? idVal) &&
                !string.IsNullOrWhiteSpace(idVal))
            {
                value = idVal;
                return true;
            }

            if (node.Attributes.TryGetValue("class", out string? clsAttr) && !string.IsNullOrWhiteSpace(clsAttr))
            {
                string? lastClsVal = null;
                ReadOnlySpan<char> clsSpan = clsAttr.AsSpan();
                foreach (Range range in clsSpan.SplitAny(" \t\r\n"))
                {
                    ReadOnlySpan<char> token = clsSpan[range].Trim();
                    if (token.IsEmpty)
                    {
                        continue;
                    }

                    if (cssRules.TryGetValue("." + token.ToString(), out Dictionary<string, string>? clsMap) &&
                        clsMap.TryGetValue(name, out string? clsVal) &&
                        !string.IsNullOrWhiteSpace(clsVal))
                    {
                        lastClsVal = clsVal;
                    }
                }

                if (lastClsVal is not null)
                {
                    value = lastClsVal;
                    return true;
                }
            }

            if (cssRules.TryGetValue(node.Tag, out Dictionary<string, string>? tagMap) &&
                tagMap.TryGetValue(name, out string? tagVal) &&
                !string.IsNullOrWhiteSpace(tagVal))
            {
                value = tagVal;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static float TryGetLengthAttribute(SvgElementNode node, string name, float currentFontSize, float fallback) =>
        TryGetExplicitLengthAttribute(node, name, currentFontSize, out float v) ? v : fallback;

    private static bool TryParseSvgLength(string? raw, float currentFontSize, float percentageBasis, out float value)
    {
        value = 0f;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        float scale = 1f;
        if (span.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].TrimEnd();
        }
        else if (span.EndsWith("rem", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^3].TrimEnd();
            scale = 16f;
        }
        else if (span.EndsWith("em", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].TrimEnd();
            scale = currentFontSize;
        }
        else if (span.EndsWith("pt", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].TrimEnd();
            scale = 96f / 72f;
        }
        else if (span.EndsWith("pc", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].TrimEnd();
            scale = 16f;
        }
        else if (span.EndsWith("in", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].TrimEnd();
            scale = 96f;
        }
        else if (span.EndsWith("cm", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].TrimEnd();
            scale = 96f / 2.54f;
        }
        else if (span.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
        {
            span = span[..^2].TrimEnd();
            scale = 96f / 25.4f;
        }
        else if (span.EndsWith('%'))
        {
            span = span[..^1].TrimEnd();
            scale = percentageBasis * 0.01f;
        }

        if (!float.TryParse(span, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ||
            !float.IsFinite(parsed))
        {
            return false;
        }

        float scaled = parsed * scale;
        if (!float.IsFinite(scaled))
        {
            return false;
        }

        value = scaled;
        return true;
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
