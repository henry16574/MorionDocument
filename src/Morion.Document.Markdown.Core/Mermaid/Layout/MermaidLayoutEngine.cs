using System.Globalization;
using System.Text;
using Morion.Document.Markdown.Core.Contracts;

namespace Morion.Document.Markdown.Core.Mermaid.Layout;

/// <summary>
/// 平台無關且 100% 決定性之 Mermaid 圖表自動排版引擎（輸出 <see cref="MermaidLayoutDiagram"/> 供 SVG 與 WinUI 原生向量卡片共用）。
/// </summary>
public static class MermaidLayoutEngine
{
    internal const string TokenBg = "--morion-mermaid-bg";
    internal const string TokenNodeBg = "--morion-mermaid-node-bg";
    internal const string TokenNodeBorder = "--morion-mermaid-node-border";
    internal const string TokenEdge = "--morion-mermaid-edge";
    internal const string TokenText = "--morion-mermaid-text";
    internal const string TokenAccent = "--morion-mermaid-accent";
    internal const string TokenGroupBg = "--morion-mermaid-group-bg";
    internal const string TokenGroupBorder = "--morion-mermaid-group-border";
    internal const string TokenMuted = "--morion-mermaid-muted";

    internal static readonly string[] SeriesTokens =
    [
        "--morion-mermaid-series-0",
        "--morion-mermaid-series-1",
        "--morion-mermaid-series-2",
        "--morion-mermaid-series-3",
        "--morion-mermaid-series-4",
        "--morion-mermaid-series-5",
        "--morion-mermaid-series-6",
        "--morion-mermaid-series-7"
    ];

    /// <summary>
    /// 依據圖表結構模型與排版組態計算決定性向量幾何排版。
    /// </summary>
    /// <param name="document">已解析之 Mermaid 圖表文件。</param>
    /// <param name="options">選填排版組態；為 <see langword="null"/> 或不合規時自動採用 <see cref="MermaidLayoutOptions.Default"/>。</param>
    /// <returns>保證滿足 <see cref="MermaidLayoutDiagram.IsValidSemanticContract"/> 且具正尺寸之排版模型。</returns>
    public static MermaidLayoutDiagram ComputeLayout(MermaidDiagramDocument document, MermaidLayoutOptions? options = null)
    {
        MermaidLayoutOptions effectiveOptions = options is not null && options.IsValidSemanticContract(out _)
            ? options
            : MermaidLayoutOptions.Default;

        if (document is null)
        {
            return CreateUnknownFallback(string.Empty, null, effectiveOptions);
        }

        MermaidLayoutDiagram layout = document.Kind switch
        {
            MermaidDiagramKind.Flowchart or
            MermaidDiagramKind.State or
            MermaidDiagramKind.Class or
            MermaidDiagramKind.EntityRelationship => MermaidGraphLayoutEngine.LayoutGraph(document, effectiveOptions),

            MermaidDiagramKind.Sequence => MermaidSequenceAndChartLayoutEngine.LayoutSequence(document, effectiveOptions),
            MermaidDiagramKind.Pie => MermaidSequenceAndChartLayoutEngine.LayoutPie(document, effectiveOptions),
            MermaidDiagramKind.Gantt => MermaidSequenceAndChartLayoutEngine.LayoutGantt(document, effectiveOptions),

            MermaidDiagramKind.Mindmap => MermaidExtraChartsLayoutEngine.LayoutMindmap(document, effectiveOptions),
            MermaidDiagramKind.Timeline => MermaidExtraChartsLayoutEngine.LayoutTimeline(document, effectiveOptions),
            MermaidDiagramKind.GitGraph => MermaidExtraChartsLayoutEngine.LayoutGitGraph(document, effectiveOptions),
            MermaidDiagramKind.Journey => MermaidExtraChartsLayoutEngine.LayoutJourney(document, effectiveOptions),
            MermaidDiagramKind.QuadrantChart => MermaidExtraChartsLayoutEngine.LayoutQuadrant(document, effectiveOptions),
            MermaidDiagramKind.XyChart => MermaidExtraChartsLayoutEngine.LayoutXyChart(document, effectiveOptions),

            _ => CreateUnknownFallback(document.RawSource, document.Title, effectiveOptions)
        };

        if (!layout.IsValidSemanticContract(out _))
        {
            return CreateUnknownFallback(document.RawSource, document.Title, effectiveOptions);
        }

        return layout;
    }

    internal static MermaidLayoutDiagram CreateUnknownFallback(string? rawSource, string? title, MermaidLayoutOptions options)
    {
        string text = string.IsNullOrWhiteSpace(rawSource) ? "(empty mermaid diagram)" : rawSource;
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        double fontSize = Math.Max(11, options.FontSize - 1);
        (double textW, double textH) = MeasureText(text, fontSize);

        double pad = 20;
        double boxW = Math.Clamp(textW + (pad * 2), 240, Math.Max(320, options.MaxCanvasWidth - 32));
        double headerOffset = string.IsNullOrWhiteSpace(title) ? 0 : 28;
        double boxH = Math.Max(72, textH + (pad * 2));
        double canvasW = boxW + 32;
        double canvasH = boxH + headerOffset + 32;

        var texts = new List<MermaidLayoutText>();
        if (!string.IsNullOrWhiteSpace(title))
        {
            texts.Add(new MermaidLayoutText(title, canvasW * 0.5, 22, options.FontSize + 2, MermaidTextAnchor.Middle, true, TokenText));
        }

        double lineStep = fontSize * 1.4;
        double startY = 16 + headerOffset + pad + (fontSize * 0.5);
        for (int i = 0; i < lines.Length; i++)
        {
            texts.Add(new MermaidLayoutText(lines[i], 16 + pad, startY + (i * lineStep), fontSize, MermaidTextAnchor.Start, false, TokenText));
        }

        var shape = new MermaidLayoutShape(
            "fallback_raw",
            MermaidNodeShape.RoundedRectangle,
            16,
            16 + headerOffset,
            boxW,
            boxH,
            Label: null,
            FillToken: TokenNodeBg,
            StrokeToken: TokenGroupBorder,
            CornerRadius: 8,
            PathData: BuildShapePathData(MermaidNodeShape.RoundedRectangle, 16, 16 + headerOffset, boxW, boxH, 8));

        return new MermaidLayoutDiagram
        {
            Kind = MermaidDiagramKind.Unknown,
            Width = canvasW,
            Height = canvasH,
            Title = title,
            Shapes = [shape],
            Texts = texts,
            FallbackRawText = rawSource ?? string.Empty
        };
    }

    internal static (double Width, double Height) MeasureText(string? text, double fontSize)
    {
        if (string.IsNullOrEmpty(text))
        {
            return (0, fontSize * 1.35);
        }

        string normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        string[] lines = normalized.Split('\n');
        double maxWidth = 0;

        foreach (string line in lines)
        {
            double w = 0;
            foreach (char ch in line)
            {
                if (IsCjkOrFullWidth(ch))
                {
                    w += fontSize * 1.02;
                }
                else if (ch is 'W' or 'M' or '@' or '%' or '&')
                {
                    w += fontSize * 0.74;
                }
                else if (ch is 'i' or 'l' or 'I' or '1' or '.' or ',' or ':' or ';' or '!' or '|' or ' ' or '\'' or '(' or ')' or '[' or ']')
                {
                    w += fontSize * 0.36;
                }
                else
                {
                    w += fontSize * 0.58;
                }
            }

            if (w > maxWidth)
            {
                maxWidth = w;
            }
        }

        return (maxWidth, Math.Max(1, lines.Length) * fontSize * 1.38);
    }

    private static bool IsCjkOrFullWidth(char c) =>
        (c >= '\u4E00' && c <= '\u9FFF') ||
        (c >= '\u3400' && c <= '\u4DBF') ||
        (c >= '\u3000' && c <= '\u303F') ||
        (c >= '\u3040' && c <= '\u30FF') ||
        (c >= '\uAC00' && c <= '\uD7AF') ||
        (c >= '\uFF00' && c <= '\uFFEF');

    internal static string F(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    internal static string BuildShapePathData(
        MermaidNodeShape shape,
        double x,
        double y,
        double width,
        double height,
        double cornerRadius = 6,
        List<MermaidPoint>? outPoints = null)
    {
        double w = Math.Max(4, width);
        double h = Math.Max(4, height);
        double cx = x + (w * 0.5);
        double cy = y + (h * 0.5);

        switch (shape)
        {
            case MermaidNodeShape.RoundedRectangle:
                return BuildRoundedRectPath(x, y, w, h, Math.Min(cornerRadius, Math.Min(w, h) * 0.45));

            case MermaidNodeShape.Stadium:
                return BuildRoundedRectPath(x, y, w, h, Math.Min(w, h) * 0.5);

            case MermaidNodeShape.Subroutine:
            {
                double inset = Math.Min(10, w * 0.16);
                return $"M {F(x)} {F(y)} L {F(x + w)} {F(y)} L {F(x + w)} {F(y + h)} L {F(x)} {F(y + h)} Z " +
                       $"M {F(x + inset)} {F(y)} L {F(x + inset)} {F(y + h)} " +
                       $"M {F(x + w - inset)} {F(y)} L {F(x + w - inset)} {F(y + h)}";
            }

            case MermaidNodeShape.Cylinder:
            {
                double ry = Math.Min(10, h * 0.22);
                double rx = w * 0.5;
                double topY = y + ry;
                double botY = y + h - ry;
                return $"M {F(x)} {F(topY)} " +
                       $"A {F(rx)} {F(ry)} 0 1 1 {F(x + w)} {F(topY)} " +
                       $"L {F(x + w)} {F(botY)} " +
                       $"A {F(rx)} {F(ry)} 0 1 1 {F(x)} {F(botY)} Z " +
                       $"M {F(x)} {F(topY)} A {F(rx)} {F(ry)} 0 0 0 {F(x + w)} {F(topY)}";
            }

            case MermaidNodeShape.Circle:
            case MermaidNodeShape.StartState:
            {
                double r = Math.Max(2, Math.Min(w, h) * 0.5);
                return BuildCirclePath(cx, cy, r);
            }

            case MermaidNodeShape.DoubleCircle:
            case MermaidNodeShape.EndState:
            {
                double rOuter = Math.Max(3, Math.Min(w, h) * 0.5);
                double rInner = Math.Max(1.5, rOuter * 0.7);
                return BuildCirclePath(cx, cy, rOuter) + " " + BuildCirclePath(cx, cy, rInner);
            }

            case MermaidNodeShape.Asymmetric:
            {
                double notch = Math.Min(14, w * 0.2);
                MermaidPoint[] pts =
                [
                    new(x, y),
                    new(x + w, y),
                    new(x + w, y + h),
                    new(x, y + h),
                    new(x + notch, cy)
                ];
                outPoints?.AddRange(pts);
                return BuildPolygonPath(pts);
            }

            case MermaidNodeShape.Diamond:
            {
                MermaidPoint[] pts =
                [
                    new(cx, y),
                    new(x + w, cy),
                    new(cx, y + h),
                    new(x, cy)
                ];
                outPoints?.AddRange(pts);
                return BuildPolygonPath(pts);
            }

            case MermaidNodeShape.Hexagon:
            {
                double inset = Math.Min(16, w * 0.22);
                MermaidPoint[] pts =
                [
                    new(x + inset, y),
                    new(x + w - inset, y),
                    new(x + w, cy),
                    new(x + w - inset, y + h),
                    new(x + inset, y + h),
                    new(x, cy)
                ];
                outPoints?.AddRange(pts);
                return BuildPolygonPath(pts);
            }

            case MermaidNodeShape.Parallelogram:
            {
                double skew = Math.Min(16, w * 0.22);
                MermaidPoint[] pts =
                [
                    new(x + skew, y),
                    new(x + w, y),
                    new(x + w - skew, y + h),
                    new(x, y + h)
                ];
                outPoints?.AddRange(pts);
                return BuildPolygonPath(pts);
            }

            case MermaidNodeShape.ParallelogramAlt:
            {
                double skew = Math.Min(16, w * 0.22);
                MermaidPoint[] pts =
                [
                    new(x, y),
                    new(x + w - skew, y),
                    new(x + w, y + h),
                    new(x + skew, y + h)
                ];
                outPoints?.AddRange(pts);
                return BuildPolygonPath(pts);
            }

            case MermaidNodeShape.Trapezoid:
            {
                double inset = Math.Min(16, w * 0.22);
                MermaidPoint[] pts =
                [
                    new(x + inset, y),
                    new(x + w - inset, y),
                    new(x + w, y + h),
                    new(x, y + h)
                ];
                outPoints?.AddRange(pts);
                return BuildPolygonPath(pts);
            }

            case MermaidNodeShape.TrapezoidAlt:
            {
                double inset = Math.Min(16, w * 0.22);
                MermaidPoint[] pts =
                [
                    new(x, y),
                    new(x + w, y),
                    new(x + w - inset, y + h),
                    new(x + inset, y + h)
                ];
                outPoints?.AddRange(pts);
                return BuildPolygonPath(pts);
            }

            case MermaidNodeShape.ForkJoin:
                return BuildRoundedRectPath(x, y, w, h, Math.Min(4, Math.Min(w, h) * 0.5));

            case MermaidNodeShape.Rectangle:
            default:
            {
                MermaidPoint[] pts =
                [
                    new(x, y),
                    new(x + w, y),
                    new(x + w, y + h),
                    new(x, y + h)
                ];
                outPoints?.AddRange(pts);
                return BuildPolygonPath(pts);
            }
        }
    }

    internal static string BuildRoundedRectPath(double x, double y, double w, double h, double r)
    {
        if (r <= 0.1)
        {
            return $"M {F(x)} {F(y)} L {F(x + w)} {F(y)} L {F(x + w)} {F(y + h)} L {F(x)} {F(y + h)} Z";
        }

        double rx = Math.Min(r, w * 0.5);
        double ry = Math.Min(r, h * 0.5);
        return $"M {F(x + rx)} {F(y)} " +
               $"L {F(x + w - rx)} {F(y)} " +
               $"A {F(rx)} {F(ry)} 0 0 1 {F(x + w)} {F(y + ry)} " +
               $"L {F(x + w)} {F(y + h - ry)} " +
               $"A {F(rx)} {F(ry)} 0 0 1 {F(x + w - rx)} {F(y + h)} " +
               $"L {F(x + rx)} {F(y + h)} " +
               $"A {F(rx)} {F(ry)} 0 0 1 {F(x)} {F(y + h - ry)} " +
               $"L {F(x)} {F(y + ry)} " +
               $"A {F(rx)} {F(ry)} 0 0 1 {F(x + rx)} {F(y)} Z";
    }

    internal static string BuildCirclePath(double cx, double cy, double r)
    {
        double topY = cy - r;
        double botY = cy + r;
        return $"M {F(cx)} {F(topY)} " +
               $"A {F(r)} {F(r)} 0 1 0 {F(cx)} {F(botY)} " +
               $"A {F(r)} {F(r)} 0 1 0 {F(cx)} {F(topY)} Z";
    }

    internal static string BuildPolygonPath(IReadOnlyList<MermaidPoint> points)
    {
        if (points.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"M {F(points[0].X)} {F(points[0].Y)}");
        for (int i = 1; i < points.Count; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $" L {F(points[i].X)} {F(points[i].Y)}");
        }

        sb.Append(" Z");
        return sb.ToString();
    }

    internal static MermaidPoint ClipToShapePerimeter(
        MermaidPoint center,
        double width,
        double height,
        MermaidPoint toward,
        MermaidNodeShape shape)
    {
        double dx = toward.X - center.X;
        double dy = toward.Y - center.Y;
        double len = double.Hypot(dx, dy);
        if (len < 0.001)
        {
            return center;
        }

        double ux = dx / len;
        double uy = dy / len;

        if (shape is MermaidNodeShape.Circle or MermaidNodeShape.DoubleCircle or MermaidNodeShape.StartState or MermaidNodeShape.EndState)
        {
            double r = Math.Min(width, height) * 0.5;
            return new MermaidPoint(center.X + (ux * r), center.Y + (uy * r));
        }

        double hw = Math.Max(2, width * 0.5);
        double hh = Math.Max(2, height * 0.5);

        if (shape == MermaidNodeShape.Diamond)
        {
            double denom = (Math.Abs(ux) / hw) + (Math.Abs(uy) / hh);
            double t = denom > 0.0001 ? 1.0 / denom : 0;
            return new MermaidPoint(center.X + (ux * t), center.Y + (uy * t));
        }

        double tx = Math.Abs(ux) > 0.0001 ? hw / Math.Abs(ux) : double.PositiveInfinity;
        double ty = Math.Abs(uy) > 0.0001 ? hh / Math.Abs(uy) : double.PositiveInfinity;
        double scale = Math.Min(tx, ty);
        return new MermaidPoint(center.X + (ux * scale), center.Y + (uy * scale));
    }

    internal static string? BuildArrowHeadPathData(MermaidPoint from, MermaidPoint tip, MermaidArrowHead head, double size = 9)
    {
        if (head == MermaidArrowHead.None)
        {
            return null;
        }

        double dx = tip.X - from.X;
        double dy = tip.Y - from.Y;
        double len = double.Hypot(dx, dy);
        if (len < 0.001)
        {
            return null;
        }

        double ux = dx / len;
        double uy = dy / len;
        double px = -uy;
        double py = ux;

        switch (head)
        {
            case MermaidArrowHead.Arrow:
            case MermaidArrowHead.Triangle:
            {
                double halfW = size * 0.48;
                MermaidPoint left = new(tip.X - (ux * size) + (px * halfW), tip.Y - (uy * size) + (py * halfW));
                MermaidPoint right = new(tip.X - (ux * size) - (px * halfW), tip.Y - (uy * size) - (py * halfW));
                return $"M {F(tip.X)} {F(tip.Y)} L {F(left.X)} {F(left.Y)} L {F(right.X)} {F(right.Y)} Z";
            }

            case MermaidArrowHead.FilledDiamond:
            case MermaidArrowHead.OpenDiamond:
            {
                double halfL = size * 0.65;
                double halfW = size * 0.42;
                MermaidPoint midLeft = new(tip.X - (ux * halfL) + (px * halfW), tip.Y - (uy * halfL) + (py * halfW));
                MermaidPoint back = new(tip.X - (ux * halfL * 2), tip.Y - (uy * halfL * 2));
                MermaidPoint midRight = new(tip.X - (ux * halfL) - (px * halfW), tip.Y - (uy * halfL) - (py * halfW));
                return $"M {F(tip.X)} {F(tip.Y)} L {F(midLeft.X)} {F(midLeft.Y)} L {F(back.X)} {F(back.Y)} L {F(midRight.X)} {F(midRight.Y)} Z";
            }

            case MermaidArrowHead.Circle:
            {
                double r = size * 0.36;
                double cx = tip.X - (ux * r);
                double cy = tip.Y - (uy * r);
                return BuildCirclePath(cx, cy, r);
            }

            case MermaidArrowHead.Cross:
            {
                double c = size * 0.45;
                double cx = tip.X - (ux * c);
                double cy = tip.Y - (uy * c);
                return $"M {F(cx - c)} {F(cy - c)} L {F(cx + c)} {F(cy + c)} M {F(cx + c)} {F(cy - c)} L {F(cx - c)} {F(cy + c)}";
            }

            case MermaidArrowHead.CrowFootOne:
            {
                double barOffset = size * 0.55;
                double halfW = size * 0.55;
                MermaidPoint p1 = new(tip.X - (ux * barOffset) + (px * halfW), tip.Y - (uy * barOffset) + (py * halfW));
                MermaidPoint p2 = new(tip.X - (ux * barOffset) - (px * halfW), tip.Y - (uy * barOffset) - (py * halfW));
                return $"M {F(p1.X)} {F(p1.Y)} L {F(p2.X)} {F(p2.Y)}";
            }

            case MermaidArrowHead.CrowFootMany:
            {
                double spread = size * 0.9;
                double halfW = size * 0.6;
                MermaidPoint stem = new(tip.X - (ux * spread), tip.Y - (uy * spread));
                MermaidPoint w1 = new(tip.X + (px * halfW), tip.Y + (py * halfW));
                MermaidPoint w2 = new(tip.X - (px * halfW), tip.Y - (py * halfW));
                return $"M {F(stem.X)} {F(stem.Y)} L {F(w1.X)} {F(w1.Y)} M {F(stem.X)} {F(stem.Y)} L {F(w2.X)} {F(w2.Y)} M {F(stem.X)} {F(stem.Y)} L {F(tip.X)} {F(tip.Y)}";
            }

            default:
                return null;
        }
    }
}
