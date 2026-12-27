using System.Globalization;
using System.Net;
using System.Text;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid.Layout;
using Morion.Document.Markdown.Core.Mermaid.Parsing;

namespace Morion.Document.Markdown.Core.Mermaid.Rendering;

/// <summary>
/// 純託管、零 XSS 風險且支援 CSS 主題變數之 Mermaid SVG 與 HTML 卡片算繪器。
/// </summary>
public static class MermaidSvgRenderer
{
    private static readonly Dictionary<string, string> TokenFallbacks = new(StringComparer.Ordinal)
    {
        [MermaidLayoutEngine.TokenBg] = "#ffffff",
        [MermaidLayoutEngine.TokenNodeBg] = "#f8fafc",
        [MermaidLayoutEngine.TokenNodeBorder] = "#3b82f6",
        [MermaidLayoutEngine.TokenEdge] = "#64748b",
        [MermaidLayoutEngine.TokenText] = "#0f172a",
        [MermaidLayoutEngine.TokenAccent] = "#2563eb",
        [MermaidLayoutEngine.TokenGroupBg] = "rgba(148, 163, 184, 0.10)",
        [MermaidLayoutEngine.TokenGroupBorder] = "#94a3b8",
        [MermaidLayoutEngine.TokenMuted] = "#64748b",
        ["--morion-mermaid-series-0"] = "#3b82f6",
        ["--morion-mermaid-series-1"] = "#10b981",
        ["--morion-mermaid-series-2"] = "#f59e0b",
        ["--morion-mermaid-series-3"] = "#ef4444",
        ["--morion-mermaid-series-4"] = "#8b5cf6",
        ["--morion-mermaid-series-5"] = "#06b6d4",
        ["--morion-mermaid-series-6"] = "#ec4899",
        ["--morion-mermaid-series-7"] = "#6366f1"
    };

    /// <summary>
    /// 將 <see cref="MermaidDiagramDocument"/> 自動排版並算繪為合法 XML <c>&lt;svg&gt;</c> 字串。
    /// </summary>
    /// <param name="document">已解析之 Mermaid 圖表文件。</param>
    /// <param name="options">選填排版與 SVG 算繪組態。</param>
    /// <returns>含 <c>viewBox</c> 與嚴格編碼文字之 SVG 向量字串。</returns>
    public static string RenderSvg(MermaidDiagramDocument document, MermaidLayoutOptions? options = null)
    {
        MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(document, options);
        return RenderSvg(layout, options);
    }

    /// <summary>
    /// 將已排版之 <see cref="MermaidLayoutDiagram"/> 算繪為合法 XML <c>&lt;svg&gt;</c> 字串。
    /// </summary>
    /// <param name="layout">已完成座標計算之圖表排版模型。</param>
    /// <param name="options">選填算繪組態（控制是否輸出 <c>var(--morion-mermaid-*)</c> CSS 變數）。</param>
    /// <returns>含 <c>viewBox</c> 與嚴格編碼文字之 SVG 向量字串。</returns>
    public static string RenderSvg(MermaidLayoutDiagram layout, MermaidLayoutOptions? options = null)
    {
        MermaidLayoutOptions effectiveOptions = options is not null && options.IsValidSemanticContract(out _)
            ? options
            : MermaidLayoutOptions.Default;

        if (layout is null || !layout.IsValidSemanticContract(out _))
        {
            layout = MermaidLayoutEngine.CreateUnknownFallback(layout?.FallbackRawText, layout?.Title, effectiveOptions);
        }

        bool useCssVars = effectiveOptions.EnableCssVariables;
        string bgColor = ResolveColor(MermaidLayoutEngine.TokenBg, MermaidLayoutEngine.TokenBg, useCssVars);
        string textColor = ResolveColor(MermaidLayoutEngine.TokenText, MermaidLayoutEngine.TokenText, useCssVars);
        string widthStr = F(layout.Width);
        string heightStr = F(layout.Height);
        string ariaLabel = EncodeAttr(string.IsNullOrWhiteSpace(layout.Title) ? $"{layout.Kind} diagram" : layout.Title);

        var sb = new StringBuilder(2048);
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"morion-mermaid-svg\" viewBox=\"0 0 {widthStr} {heightStr}\" width=\"{widthStr}\" height=\"{heightStr}\" role=\"img\" aria-label=\"{ariaLabel}\">");
        sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"0\" y=\"0\" width=\"{widthStr}\" height=\"{heightStr}\" rx=\"8\" fill=\"{EncodeAttr(bgColor)}\" />");

        RenderGroups(layout.Groups, useCssVars, sb);
        RenderConnectors(layout.Connectors, bgColor, useCssVars, sb);
        RenderShapes(layout.Shapes, layout.Texts.Count == 0, useCssVars, textColor, sb);
        RenderTexts(layout.Texts, useCssVars, sb);

        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>
    /// 將 <see cref="MermaidDiagramDocument"/> 包裝為含標頭、SVG 畫布與原始碼折疊區（或 <see cref="MermaidDiagramKind.Unknown"/> 安全回退）之 HTML 卡片。
    /// </summary>
    /// <param name="document">已解析之 Mermaid 圖表文件。</param>
    /// <param name="options">選填排版與 SVG 算繪組態。</param>
    /// <returns>可安全嵌入 HTML 文件且相容 <c>MarkdownColorPillHtmlRenderer.Enhance</c> 之卡片 HTML。</returns>
    public static string RenderCardHtml(MermaidDiagramDocument document, MermaidLayoutOptions? options = null)
    {
        MermaidDiagramDocument safeDoc = document ?? MermaidParser.CreateUnknownDocument(string.Empty, ["MERMAID_NULL_DOCUMENT"]);
        string kindAttr = EncodeAttr(safeDoc.Kind.ToString().ToLowerInvariant());
        string kindDisplay = EncodeText(safeDoc.Kind.ToString());

        var sb = new StringBuilder(2560);
        sb.Append(CultureInfo.InvariantCulture, $"<div class=\"morion-mermaid-card\" data-mermaid-kind=\"{kindAttr}\">");
        sb.Append("<div class=\"morion-mermaid-card-header\">");
        sb.Append(CultureInfo.InvariantCulture, $"<span class=\"morion-mermaid-kind\">{kindDisplay}</span>");
        if (!string.IsNullOrWhiteSpace(safeDoc.Title))
        {
            sb.Append(CultureInfo.InvariantCulture, $"<span class=\"morion-mermaid-title\">{EncodeText(safeDoc.Title)}</span>");
        }

        sb.Append("</div>");

        if (safeDoc.Kind == MermaidDiagramKind.Unknown)
        {
            sb.Append("<pre class=\"morion-mermaid-fallback\"><code>");
            sb.Append(EncodeText(safeDoc.RawSource));
            sb.Append("</code></pre>");
        }
        else
        {
            string svg = RenderSvg(safeDoc, options);
            sb.Append("<div class=\"morion-mermaid-canvas\">");
            sb.Append(svg);
            sb.Append("</div>");

            if (!string.IsNullOrWhiteSpace(safeDoc.RawSource))
            {
                sb.Append("<details class=\"morion-mermaid-source\"><summary>Mermaid Source</summary><pre><code>");
                sb.Append(EncodeText(safeDoc.RawSource));
                sb.Append("</code></pre></details>");
            }
        }

        sb.Append("</div>");
        return sb.ToString();
    }

    private static void RenderGroups(IReadOnlyList<MermaidLayoutGroup> groups, bool useCssVars, StringBuilder sb)
    {
        foreach (MermaidLayoutGroup group in groups)
        {
            string fill = ResolveColor(group.FillToken, MermaidLayoutEngine.TokenGroupBg, useCssVars);
            string stroke = ResolveColor(group.StrokeToken, MermaidLayoutEngine.TokenGroupBorder, useCssVars);
            string textCol = ResolveColor(MermaidLayoutEngine.TokenText, MermaidLayoutEngine.TokenText, useCssVars);

            sb.Append("<g class=\"morion-mermaid-group\">");
            sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(group.X)}\" y=\"{F(group.Y)}\" width=\"{F(group.Width)}\" height=\"{F(group.Height)}\" rx=\"{F(group.CornerRadius)}\" fill=\"{EncodeAttr(fill)}\" stroke=\"{EncodeAttr(stroke)}\" stroke-width=\"1.2\" />");
            if (!string.IsNullOrWhiteSpace(group.Label))
            {
                sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{F(group.X + 12)}\" y=\"{F(group.Y + 16)}\" font-size=\"12\" font-weight=\"600\" font-family=\"sans-serif\" fill=\"{EncodeAttr(textCol)}\">{EncodeText(group.Label)}</text>");
            }

            sb.Append("</g>");
        }
    }

    private static void RenderShapes(
        IReadOnlyList<MermaidLayoutShape> shapes,
        bool fallbackRenderShapeLabels,
        bool useCssVars,
        string defaultTextColor,
        StringBuilder sb)
    {
        foreach (MermaidLayoutShape shape in shapes)
        {
            string fill = ResolveColor(shape.FillToken, MermaidLayoutEngine.TokenNodeBg, useCssVars);
            string stroke = ResolveColor(shape.StrokeToken, MermaidLayoutEngine.TokenNodeBorder, useCssVars);
            string pathData = !string.IsNullOrWhiteSpace(shape.PathData)
                ? shape.PathData
                : MermaidLayoutEngine.BuildShapePathData(shape.Shape, shape.X, shape.Y, shape.Width, shape.Height, shape.CornerRadius);

            sb.Append("<g class=\"morion-mermaid-node\">");
            sb.Append(CultureInfo.InvariantCulture, $"<path d=\"{EncodeAttr(pathData)}\" fill=\"{EncodeAttr(fill)}\" stroke=\"{EncodeAttr(stroke)}\" stroke-width=\"1.5\" stroke-linejoin=\"round\" />");

            if (fallbackRenderShapeLabels && !string.IsNullOrWhiteSpace(shape.Label))
            {
                double cx = shape.X + (shape.Width * 0.5);
                double cy = shape.Y + (shape.Height * 0.5);
                AppendMultilineSvgText(shape.Label, cx, cy, 13, MermaidTextAnchor.Middle, false, defaultTextColor, sb);
            }

            sb.Append("</g>");
        }
    }

    private static void RenderConnectors(
        IReadOnlyList<MermaidLayoutConnector> connectors,
        string bgColor,
        bool useCssVars,
        StringBuilder sb)
    {
        string labelTextCol = ResolveColor(MermaidLayoutEngine.TokenText, MermaidLayoutEngine.TokenText, useCssVars);

        foreach (MermaidLayoutConnector conn in connectors)
        {
            if (conn.Points.Count < 2)
            {
                continue;
            }

            string stroke = ResolveColor(conn.StrokeToken, MermaidLayoutEngine.TokenEdge, useCssVars);
            string strokeWidth = conn.LineStyle == MermaidEdgeLineStyle.Thick ? "2.6" : "1.5";
            string dashAttr = conn.LineStyle == MermaidEdgeLineStyle.Dotted ? " stroke-dasharray=\"5,4\"" : string.Empty;
            string opacityAttr = conn.LineStyle == MermaidEdgeLineStyle.Invisible ? " opacity=\"0\"" : string.Empty;

            var ptsBuilder = new StringBuilder();
            for (int i = 0; i < conn.Points.Count; i++)
            {
                if (i > 0) ptsBuilder.Append(' ');
                ptsBuilder.Append(CultureInfo.InvariantCulture, $"{F(conn.Points[i].X)},{F(conn.Points[i].Y)}");
            }

            sb.Append(CultureInfo.InvariantCulture, $"<g class=\"morion-mermaid-edge\"{opacityAttr}>");
            sb.Append(CultureInfo.InvariantCulture, $"<polyline points=\"{ptsBuilder}\" fill=\"none\" stroke=\"{EncodeAttr(stroke)}\" stroke-width=\"{strokeWidth}\" stroke-linecap=\"round\" stroke-linejoin=\"round\"{dashAttr} />");

            if (conn.LineStyle != MermaidEdgeLineStyle.Invisible)
            {
                AppendArrowMarker(conn.Points[^2], conn.Points[^1], conn.TargetArrow, stroke, bgColor, sb);
                AppendArrowMarker(conn.Points[1], conn.Points[0], conn.SourceArrow, stroke, bgColor, sb);
            }

            if (!string.IsNullOrWhiteSpace(conn.Label))
            {
                MermaidPoint lp = conn.LabelPosition ?? ComputePolylineMidpoint(conn.Points);
                (double lw, double lh) = MermaidLayoutEngine.MeasureText(conn.Label, 11.5);
                double padX = 6;
                double padY = 3;
                double rw = lw + (padX * 2);
                double rh = lh + (padY * 2);
                sb.Append(CultureInfo.InvariantCulture, $"<rect x=\"{F(lp.X - (rw * 0.5))}\" y=\"{F(lp.Y - (rh * 0.5))}\" width=\"{F(rw)}\" height=\"{F(rh)}\" rx=\"4\" fill=\"{EncodeAttr(bgColor)}\" />");
                AppendMultilineSvgText(conn.Label, lp.X, lp.Y, 11.5, MermaidTextAnchor.Middle, false, labelTextCol, sb);
            }

            sb.Append("</g>");
        }
    }

    private static void AppendArrowMarker(
        MermaidPoint from,
        MermaidPoint tip,
        MermaidArrowHead head,
        string strokeColor,
        string bgColor,
        StringBuilder sb)
    {
        string? arrowPath = MermaidLayoutEngine.BuildArrowHeadPathData(from, tip, head);
        if (string.IsNullOrEmpty(arrowPath))
        {
            return;
        }

        string fill = head switch
        {
            MermaidArrowHead.Triangle or MermaidArrowHead.OpenDiamond => bgColor,
            MermaidArrowHead.Cross or MermaidArrowHead.CrowFootOne or MermaidArrowHead.CrowFootMany => "none",
            _ => strokeColor
        };

        sb.Append(CultureInfo.InvariantCulture, $"<path d=\"{EncodeAttr(arrowPath)}\" fill=\"{EncodeAttr(fill)}\" stroke=\"{EncodeAttr(strokeColor)}\" stroke-width=\"1.4\" stroke-linejoin=\"round\" />");
    }

    private static void RenderTexts(IReadOnlyList<MermaidLayoutText> texts, bool useCssVars, StringBuilder sb)
    {
        foreach (MermaidLayoutText text in texts)
        {
            if (string.IsNullOrEmpty(text.Text))
            {
                continue;
            }

            string fill = ResolveColor(text.FillToken, MermaidLayoutEngine.TokenText, useCssVars);
            AppendMultilineSvgText(text.Text, text.X, text.Y, text.FontSize, text.Anchor, text.IsBold, fill, sb);
        }
    }

    private static void AppendMultilineSvgText(
        string text,
        double x,
        double y,
        double fontSize,
        MermaidTextAnchor anchor,
        bool isBold,
        string fillColor,
        StringBuilder sb)
    {
        string anchorStr = anchor switch
        {
            MermaidTextAnchor.Start => "start",
            MermaidTextAnchor.End => "end",
            _ => "middle"
        };
        string weightAttr = isBold ? " font-weight=\"600\"" : string.Empty;
        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] lines = normalized.Split('\n');

        if (lines.Length == 1)
        {
            sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{F(x)}\" y=\"{F(y)}\" font-size=\"{F(fontSize)}\"{weightAttr} font-family=\"sans-serif\" text-anchor=\"{anchorStr}\" dominant-baseline=\"central\" fill=\"{EncodeAttr(fillColor)}\">{EncodeText(lines[0])}</text>");
            return;
        }

        double lineHeight = fontSize * 1.32;
        double startY = y - (((lines.Length - 1) * lineHeight) * 0.5);
        sb.Append(CultureInfo.InvariantCulture, $"<text x=\"{F(x)}\" y=\"{F(startY)}\" font-size=\"{F(fontSize)}\"{weightAttr} font-family=\"sans-serif\" text-anchor=\"{anchorStr}\" dominant-baseline=\"central\" fill=\"{EncodeAttr(fillColor)}\">");
        for (int i = 0; i < lines.Length; i++)
        {
            string dy = i == 0 ? "0" : F(lineHeight);
            sb.Append(CultureInfo.InvariantCulture, $"<tspan x=\"{F(x)}\" dy=\"{dy}\">{EncodeText(lines[i])}</tspan>");
        }

        sb.Append("</text>");
    }

    private static MermaidPoint ComputePolylineMidpoint(IReadOnlyList<MermaidPoint> points)
    {
        if (points.Count == 0) return new MermaidPoint(0, 0);
        if (points.Count == 1) return points[0];
        int mid = points.Count / 2;
        return new MermaidPoint((points[mid - 1].X + points[mid].X) * 0.5, (points[mid - 1].Y + points[mid].Y) * 0.5);
    }

    private static string ResolveColor(string? token, string defaultToken, bool useCssVariables)
    {
        string key = string.IsNullOrWhiteSpace(token) ? defaultToken : token.Trim();
        if (key.StartsWith("--", StringComparison.Ordinal))
        {
            string fallback = TokenFallbacks.TryGetValue(key, out string? fb) ? fb : "#64748b";
            return useCssVariables ? $"var({key}, {fallback})" : fallback;
        }

        return key;
    }

    private static string EncodeText(string? value) =>
        WebUtility.HtmlEncode(MermaidParser.EscapeXmlText(value));

    private static string EncodeAttr(string? value) =>
        WebUtility.HtmlEncode(MermaidParser.EscapeXmlText(value));

    private static string F(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);
}
