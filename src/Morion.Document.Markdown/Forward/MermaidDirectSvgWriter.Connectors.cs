using System;
using System.Collections.Generic;
using System.Text;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;

namespace Morion.Document.Markdown.Forward;

internal static partial class MermaidDirectSvgWriter
{
    private static void AppendConnectors(
        StringBuilder sb,
        IReadOnlyList<MermaidLayoutConnector> connectors,
        string bgColor,
        bool useCssVars)
    {
        if (connectors.Count == 0)
        {
            return;
        }

        string labelTextCol = ResolveColor(TokenText, TokenText, useCssVars);
        for (int c = 0; c < connectors.Count; c++)
        {
            MermaidLayoutConnector conn = connectors[c];
            IReadOnlyList<MermaidPoint> pts = conn.Points;
            if (pts.Count < 2)
            {
                continue;
            }

            string stroke = ResolveColor(conn.StrokeToken, TokenEdge, useCssVars);
            string strokeWidth = conn.LineStyle == MermaidEdgeLineStyle.Thick ? "2.6" : "1.5";

            sb.Append("<g class=\"morion-mermaid-edge\"");
            if (conn.LineStyle == MermaidEdgeLineStyle.Invisible)
            {
                sb.Append(" opacity=\"0\"");
            }

            sb.Append("><polyline points=\"");
            for (int i = 0; i < pts.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(' ');
                }

                AppendNumber(sb, pts[i].X);
                sb.Append(',');
                AppendNumber(sb, pts[i].Y);
            }

            sb.Append("\" fill=\"none\" stroke=\"");
            AppendXmlEncodedStripControls(sb, stroke.AsSpan());
            sb.Append("\" stroke-width=\"").Append(strokeWidth).Append("\" stroke-linecap=\"round\" stroke-linejoin=\"round\"");
            if (conn.LineStyle == MermaidEdgeLineStyle.Dotted)
            {
                sb.Append(" stroke-dasharray=\"5,4\"");
            }

            sb.Append(" />");

            if (conn.LineStyle != MermaidEdgeLineStyle.Invisible)
            {
                AppendArrowMarker(sb, pts[^2], pts[^1], conn.TargetArrow, stroke, bgColor);
                AppendArrowMarker(sb, pts[1], pts[0], conn.SourceArrow, stroke, bgColor);
            }

            if (!string.IsNullOrWhiteSpace(conn.Label))
            {
                MermaidPoint lp = conn.LabelPosition ?? ComputePolylineMidpoint(pts);
                (double lw, double lh) = MeasureConnectorLabel(conn.Label.AsSpan(), 11.5);
                double rw = lw + 12.0;
                double rh = lh + 6.0;

                sb.Append("<rect x=\"");
                AppendNumber(sb, lp.X - (rw * 0.5));
                sb.Append("\" y=\"");
                AppendNumber(sb, lp.Y - (rh * 0.5));
                sb.Append("\" width=\"");
                AppendNumber(sb, rw);
                sb.Append("\" height=\"");
                AppendNumber(sb, rh);
                sb.Append("\" rx=\"4\" fill=\"");
                AppendXmlEncodedStripControls(sb, bgColor.AsSpan());
                sb.Append("\" />");
                AppendMultilineSvgText(sb, conn.Label.AsSpan(), lp.X, lp.Y, 11.5, MermaidTextAnchor.Middle, isBold: false, labelTextCol);
            }

            sb.Append("</g>");
        }
    }

    private static void AppendArrowMarker(
        StringBuilder sb,
        MermaidPoint from,
        MermaidPoint tip,
        MermaidArrowHead head,
        string strokeColor,
        string bgColor)
    {
        if (head == MermaidArrowHead.None)
        {
            return;
        }

        double dx = tip.X - from.X;
        double dy = tip.Y - from.Y;
        double len = double.Hypot(dx, dy);
        if (len < 0.001)
        {
            return;
        }

        const double size = 9.0;
        double ux = dx / len;
        double uy = dy / len;
        double px = -uy;
        double py = ux;

        string fill = head switch
        {
            MermaidArrowHead.Triangle or MermaidArrowHead.OpenDiamond => bgColor,
            MermaidArrowHead.Cross or MermaidArrowHead.CrowFootOne or MermaidArrowHead.CrowFootMany => "none",
            _ => strokeColor
        };

        sb.Append("<path d=\"");
        switch (head)
        {
            case MermaidArrowHead.Arrow:
            case MermaidArrowHead.Triangle:
            {
                double halfW = size * 0.48;
                AppendMoveLineTriangle(
                    sb,
                    tip.X, tip.Y,
                    tip.X - (ux * size) + (px * halfW), tip.Y - (uy * size) + (py * halfW),
                    tip.X - (ux * size) - (px * halfW), tip.Y - (uy * size) - (py * halfW));
                break;
            }
            case MermaidArrowHead.FilledDiamond:
            case MermaidArrowHead.OpenDiamond:
            {
                double halfL = size * 0.65;
                double halfW = size * 0.42;
                sb.Append("M ");
                AppendNumber(sb, tip.X);
                sb.Append(' ');
                AppendNumber(sb, tip.Y);
                sb.Append(" L ");
                AppendNumber(sb, tip.X - (ux * halfL) + (px * halfW));
                sb.Append(' ');
                AppendNumber(sb, tip.Y - (uy * halfL) + (py * halfW));
                sb.Append(" L ");
                AppendNumber(sb, tip.X - (ux * halfL * 2));
                sb.Append(' ');
                AppendNumber(sb, tip.Y - (uy * halfL * 2));
                sb.Append(" L ");
                AppendNumber(sb, tip.X - (ux * halfL) - (px * halfW));
                sb.Append(' ');
                AppendNumber(sb, tip.Y - (uy * halfL) - (py * halfW));
                sb.Append(" Z");
                break;
            }
            case MermaidArrowHead.Circle:
            {
                double r = size * 0.36;
                double cx = tip.X - (ux * r);
                double cy = tip.Y - (uy * r);
                sb.Append("M ");
                AppendNumber(sb, cx - r);
                sb.Append(' ');
                AppendNumber(sb, cy);
                sb.Append(" A ");
                AppendNumber(sb, r);
                sb.Append(' ');
                AppendNumber(sb, r);
                sb.Append(" 0 1 0 ");
                AppendNumber(sb, cx + r);
                sb.Append(' ');
                AppendNumber(sb, cy);
                sb.Append(" A ");
                AppendNumber(sb, r);
                sb.Append(' ');
                AppendNumber(sb, r);
                sb.Append(" 0 1 0 ");
                AppendNumber(sb, cx - r);
                sb.Append(' ');
                AppendNumber(sb, cy);
                sb.Append(" Z");
                break;
            }
            case MermaidArrowHead.Cross:
            {
                double c = size * 0.45;
                double cx = tip.X - (ux * c);
                double cy = tip.Y - (uy * c);
                AppendSegmentPair(sb, cx - c, cy - c, cx + c, cy + c, cx + c, cy - c, cx - c, cy + c);
                break;
            }
            case MermaidArrowHead.CrowFootOne:
            {
                double barOffset = size * 0.55;
                double halfW = size * 0.55;
                sb.Append("M ");
                AppendNumber(sb, tip.X - (ux * barOffset) + (px * halfW));
                sb.Append(' ');
                AppendNumber(sb, tip.Y - (uy * barOffset) + (py * halfW));
                sb.Append(" L ");
                AppendNumber(sb, tip.X - (ux * barOffset) - (px * halfW));
                sb.Append(' ');
                AppendNumber(sb, tip.Y - (uy * barOffset) - (py * halfW));
                break;
            }
            case MermaidArrowHead.CrowFootMany:
            {
                double spread = size * 0.9;
                double halfW = size * 0.6;
                double sx = tip.X - (ux * spread);
                double sy = tip.Y - (uy * spread);
                AppendSegmentPair(sb, sx, sy, tip.X + (px * halfW), tip.Y + (py * halfW), sx, sy, tip.X - (px * halfW), tip.Y - (py * halfW));
                sb.Append(" M ");
                AppendNumber(sb, sx);
                sb.Append(' ');
                AppendNumber(sb, sy);
                sb.Append(" L ");
                AppendNumber(sb, tip.X);
                sb.Append(' ');
                AppendNumber(sb, tip.Y);
                break;
            }
            default:
            {
                double halfW = size * 0.48;
                AppendMoveLineTriangle(
                    sb,
                    tip.X, tip.Y,
                    tip.X - (ux * size) + (px * halfW), tip.Y - (uy * size) + (py * halfW),
                    tip.X - (ux * size) - (px * halfW), tip.Y - (uy * size) - (py * halfW));
                break;
            }
        }

        sb.Append("\" fill=\"");
        AppendXmlEncodedStripControls(sb, fill.AsSpan());
        sb.Append("\" stroke=\"");
        AppendXmlEncodedStripControls(sb, strokeColor.AsSpan());
        sb.Append("\" stroke-width=\"1.4\" stroke-linejoin=\"round\" />");
    }

    private static void AppendMoveLineTriangle(
        StringBuilder sb,
        double x0, double y0,
        double x1, double y1,
        double x2, double y2)
    {
        sb.Append("M ");
        AppendNumber(sb, x0);
        sb.Append(' ');
        AppendNumber(sb, y0);
        sb.Append(" L ");
        AppendNumber(sb, x1);
        sb.Append(' ');
        AppendNumber(sb, y1);
        sb.Append(" L ");
        AppendNumber(sb, x2);
        sb.Append(' ');
        AppendNumber(sb, y2);
        sb.Append(" Z");
    }

    private static void AppendSegmentPair(
        StringBuilder sb,
        double ax0, double ay0, double ax1, double ay1,
        double bx0, double by0, double bx1, double by1)
    {
        sb.Append("M ");
        AppendNumber(sb, ax0);
        sb.Append(' ');
        AppendNumber(sb, ay0);
        sb.Append(" L ");
        AppendNumber(sb, ax1);
        sb.Append(' ');
        AppendNumber(sb, ay1);
        sb.Append(" M ");
        AppendNumber(sb, bx0);
        sb.Append(' ');
        AppendNumber(sb, by0);
        sb.Append(" L ");
        AppendNumber(sb, bx1);
        sb.Append(' ');
        AppendNumber(sb, by1);
    }
}
