using System;
using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Morion.Document.Markdown.Core.Contracts;
using Morion.Document.Markdown.Core.Mermaid;
using Morion.Document.Markdown.Core.Mermaid.Layout;

namespace Morion.Document.Markdown.Forward;

/// <summary>
/// 零中繼字串配置的 Mermaid SVG 與 HTML 卡片直寫引擎，消除多次 <see cref="StringBuilder"/> 與座標字串配置。
/// </summary>
internal static partial class MermaidDirectSvgWriter
{
    private const string TokenBg = "--morion-mermaid-bg";
    private const string TokenNodeBg = "--morion-mermaid-node-bg";
    private const string TokenNodeBorder = "--morion-mermaid-node-border";
    private const string TokenEdge = "--morion-mermaid-edge";
    private const string TokenText = "--morion-mermaid-text";
    private const string TokenAccent = "--morion-mermaid-accent";
    private const string TokenGroupBg = "--morion-mermaid-group-bg";
    private const string TokenGroupBorder = "--morion-mermaid-group-border";
    private const string TokenMuted = "--morion-mermaid-muted";

    private static readonly FrozenDictionary<string, (string CssVarExpr, string StaticHex)> ColorTokenMap =
        new Dictionary<string, (string CssVarExpr, string StaticHex)>(StringComparer.Ordinal)
        {
            [TokenBg] = ("var(--morion-mermaid-bg, #ffffff)", "#ffffff"),
            [TokenNodeBg] = ("var(--morion-mermaid-node-bg, #f8fafc)", "#f8fafc"),
            [TokenNodeBorder] = ("var(--morion-mermaid-node-border, #3b82f6)", "#3b82f6"),
            [TokenEdge] = ("var(--morion-mermaid-edge, #64748b)", "#64748b"),
            [TokenText] = ("var(--morion-mermaid-text, #0f172a)", "#0f172a"),
            [TokenAccent] = ("var(--morion-mermaid-accent, #2563eb)", "#2563eb"),
            [TokenGroupBg] = ("var(--morion-mermaid-group-bg, rgba(148, 163, 184, 0.10))", "rgba(148, 163, 184, 0.10)"),
            [TokenGroupBorder] = ("var(--morion-mermaid-group-border, #94a3b8)", "#94a3b8"),
            [TokenMuted] = ("var(--morion-mermaid-muted, #64748b)", "#64748b"),
            ["--morion-mermaid-series-0"] = ("var(--morion-mermaid-series-0, #3b82f6)", "#3b82f6"),
            ["--morion-mermaid-series-1"] = ("var(--morion-mermaid-series-1, #10b981)", "#10b981"),
            ["--morion-mermaid-series-2"] = ("var(--morion-mermaid-series-2, #f59e0b)", "#f59e0b"),
            ["--morion-mermaid-series-3"] = ("var(--morion-mermaid-series-3, #ef4444)", "#ef4444"),
            ["--morion-mermaid-series-4"] = ("var(--morion-mermaid-series-4, #8b5cf6)", "#8b5cf6"),
            ["--morion-mermaid-series-5"] = ("var(--morion-mermaid-series-5, #06b6d4)", "#06b6d4"),
            ["--morion-mermaid-series-6"] = ("var(--morion-mermaid-series-6, #ec4899)", "#ec4899"),
            ["--morion-mermaid-series-7"] = ("var(--morion-mermaid-series-7, #6366f1)", "#6366f1")
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly SearchValues<char> XmlSpecialOrControlChars = BuildXmlSpecialOrControlChars();

    private static SearchValues<char> BuildXmlSpecialOrControlChars()
    {
        Span<char> chars = stackalloc char[34];
        int count = 0;
        for (int c = 0; c < 0x20; c++)
        {
            if (c is not ('\t' or '\n' or '\r'))
            {
                chars[count++] = (char)c;
            }
        }

        chars[count++] = '&';
        chars[count++] = '<';
        chars[count++] = '>';
        chars[count++] = '"';
        chars[count++] = '\'';
        return SearchValues.Create(chars[..count]);
    }

    private static readonly FrozenDictionary<MermaidDiagramKind, (string LowerAttr, string DisplayName)> KindNames =
        BuildKindNames();

    [ThreadStatic]
    private static StringBuilder? t_svgScratch;

    [ThreadStatic]
    private static bool t_svgScratchInUse;

    private static FrozenDictionary<MermaidDiagramKind, (string LowerAttr, string DisplayName)> BuildKindNames()
    {
        MermaidDiagramKind[] values = Enum.GetValues<MermaidDiagramKind>();
        var map = new Dictionary<MermaidDiagramKind, (string, string)>(values.Length);
        foreach (MermaidDiagramKind kind in values)
        {
            string display = kind.ToString();
            map[kind] = (display.ToLowerInvariant(), display);
        }

        return map.ToFrozenDictionary();
    }

    public static void AppendCardHtml(StringBuilder sb, MermaidDiagramDocument document)
    {
        (string kindAttr, string kindDisplay) = KindNames.TryGetValue(document.Kind, out (string LowerAttr, string DisplayName) names)
            ? names
            : (document.Kind.ToString().ToLowerInvariant(), document.Kind.ToString());

        sb.Append("<div class=\"morion-mermaid-card\" data-mermaid-kind=\"");
        AppendXmlEncodedStripControls(sb, kindAttr.AsSpan());
        sb.Append("\"><div class=\"morion-mermaid-card-header\"><span class=\"morion-mermaid-kind\">");
        AppendXmlEncodedStripControls(sb, kindDisplay.AsSpan());
        sb.Append("</span>");

        if (!string.IsNullOrWhiteSpace(document.Title))
        {
            sb.Append("<span class=\"morion-mermaid-title\">");
            AppendXmlEncodedStripControls(sb, document.Title.AsSpan());
            sb.Append("</span>");
        }

        sb.Append("</div>");

        if (document.Kind == MermaidDiagramKind.Unknown)
        {
            sb.Append("<pre class=\"morion-mermaid-fallback\"><code>");
            AppendXmlEncodedStripControls(sb, document.RawSource.AsSpan());
            sb.Append("</code></pre>");
        }
        else
        {
            MermaidLayoutDiagram layout = MermaidLayoutEngine.ComputeLayout(document, MermaidLayoutOptions.Default);
            sb.Append("<div class=\"morion-mermaid-canvas\">");
            AppendSvg(sb, layout, useCssVariables: true);
            sb.Append("</div>");

            if (!string.IsNullOrWhiteSpace(document.RawSource))
            {
                sb.Append("<details class=\"morion-mermaid-source\"><summary>Mermaid Source</summary><pre><code>");
                AppendXmlEncodedStripControls(sb, document.RawSource.AsSpan());
                sb.Append("</code></pre></details>");
            }
        }

        sb.Append("</div>");
    }

    public static string RenderStaticSvgString(MermaidLayoutDiagram layout)
    {
        if (!t_svgScratchInUse)
        {
            t_svgScratchInUse = true;
            StringBuilder sb = t_svgScratch ??= new StringBuilder(4096);
            sb.Clear();
            try
            {
                AppendSvg(sb, layout, useCssVariables: false);
                string result = sb.ToString();
                if (sb.Capacity > 131_072)
                {
                    sb.Clear();
                    sb.Capacity = 8192;
                }

                return result;
            }
            finally
            {
                t_svgScratchInUse = false;
            }
        }

        var fallbackSb = new StringBuilder(4096);
        AppendSvg(fallbackSb, layout, useCssVariables: false);
        return fallbackSb.ToString();
    }

    public static byte[] RenderStaticSvgUtf8Bytes(MermaidLayoutDiagram layout)
    {
        if (!t_svgScratchInUse)
        {
            t_svgScratchInUse = true;
            StringBuilder sb = t_svgScratch ??= new StringBuilder(4096);
            sb.Clear();
            try
            {
                AppendSvg(sb, layout, useCssVariables: false);
                byte[] utf8 = EncodeBuilderToUtf8(sb);
                if (sb.Capacity > 131_072)
                {
                    sb.Clear();
                    sb.Capacity = 8192;
                }

                return utf8;
            }
            finally
            {
                t_svgScratchInUse = false;
            }
        }

        var fallbackSb = new StringBuilder(4096);
        AppendSvg(fallbackSb, layout, useCssVariables: false);
        return EncodeBuilderToUtf8(fallbackSb);
    }

    private static byte[] EncodeBuilderToUtf8(StringBuilder sb)
    {
        int totalBytes = 0;
        foreach (ReadOnlyMemory<char> chunk in sb.GetChunks())
        {
            if (!chunk.IsEmpty)
            {
                totalBytes += Encoding.UTF8.GetByteCount(chunk.Span);
            }
        }

        if (totalBytes == 0)
        {
            return [];
        }

        byte[] output = GC.AllocateUninitializedArray<byte>(totalBytes);
        Encoder encoder = Encoding.UTF8.GetEncoder();
        int offset = 0;
        foreach (ReadOnlyMemory<char> chunk in sb.GetChunks())
        {
            if (chunk.IsEmpty)
            {
                continue;
            }

            encoder.Convert(chunk.Span, output.AsSpan(offset), flush: false, out _, out int bytesUsed, out _);
            offset += bytesUsed;
        }

        encoder.Convert(ReadOnlySpan<char>.Empty, output.AsSpan(offset), flush: true, out _, out int finalBytes, out _);
        offset += finalBytes;
        return offset == output.Length ? output : output.AsSpan(0, offset).ToArray();
    }

    public static void AppendSvg(StringBuilder sb, MermaidLayoutDiagram layout, bool useCssVariables)
    {
        if (layout is null || !layout.IsValidSemanticContract(out _))
        {
            layout = MermaidLayoutEngine.CreateUnknownFallback(layout?.FallbackRawText, layout?.Title, MermaidLayoutOptions.Default);
        }

        string bgColor = ResolveColor(TokenBg, TokenBg, useCssVariables);
        string textColor = ResolveColor(TokenText, TokenText, useCssVariables);

        sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" class=\"morion-mermaid-svg\" viewBox=\"0 0 ");
        AppendNumber(sb, layout.Width);
        sb.Append(' ');
        AppendNumber(sb, layout.Height);
        sb.Append("\" width=\"");
        AppendNumber(sb, layout.Width);
        sb.Append("\" height=\"");
        AppendNumber(sb, layout.Height);
        sb.Append("\" role=\"img\" aria-label=\"");
        if (!string.IsNullOrWhiteSpace(layout.Title))
        {
            AppendXmlEncodedStripControls(sb, layout.Title.AsSpan());
        }
        else
        {
            string kindDisplay = KindNames.TryGetValue(layout.Kind, out (string LowerAttr, string DisplayName) names)
                ? names.DisplayName
                : layout.Kind.ToString();
            AppendXmlEncodedStripControls(sb, kindDisplay.AsSpan());
            sb.Append(" diagram");
        }

        sb.Append("\"><rect x=\"0\" y=\"0\" width=\"");
        AppendNumber(sb, layout.Width);
        sb.Append("\" height=\"");
        AppendNumber(sb, layout.Height);
        sb.Append("\" rx=\"8\" fill=\"");
        AppendXmlEncodedStripControls(sb, bgColor.AsSpan());
        sb.Append("\" />");

        AppendGroups(sb, layout.Groups, useCssVariables);
        AppendConnectors(sb, layout.Connectors, bgColor, useCssVariables);
        AppendShapes(sb, layout.Shapes, layout.Texts.Count == 0, useCssVariables, textColor);
        AppendTexts(sb, layout.Texts, useCssVariables);

        sb.Append("</svg>");
    }

    private static void AppendGroups(StringBuilder sb, IReadOnlyList<MermaidLayoutGroup> groups, bool useCssVars)
    {
        if (groups.Count == 0)
        {
            return;
        }

        string textCol = ResolveColor(TokenText, TokenText, useCssVars);
        for (int i = 0; i < groups.Count; i++)
        {
            MermaidLayoutGroup group = groups[i];
            string fill = ResolveColor(group.FillToken, TokenGroupBg, useCssVars);
            string stroke = ResolveColor(group.StrokeToken, TokenGroupBorder, useCssVars);

            sb.Append("<g class=\"morion-mermaid-group\"><rect x=\"");
            AppendNumber(sb, group.X);
            sb.Append("\" y=\"");
            AppendNumber(sb, group.Y);
            sb.Append("\" width=\"");
            AppendNumber(sb, group.Width);
            sb.Append("\" height=\"");
            AppendNumber(sb, group.Height);
            sb.Append("\" rx=\"");
            AppendNumber(sb, group.CornerRadius);
            sb.Append("\" fill=\"");
            AppendXmlEncodedStripControls(sb, fill.AsSpan());
            sb.Append("\" stroke=\"");
            AppendXmlEncodedStripControls(sb, stroke.AsSpan());
            sb.Append("\" stroke-width=\"1.2\" />");

            if (!string.IsNullOrWhiteSpace(group.Label))
            {
                sb.Append("<text x=\"");
                AppendNumber(sb, group.X + 12);
                sb.Append("\" y=\"");
                AppendNumber(sb, group.Y + 16);
                sb.Append("\" font-size=\"12\" font-weight=\"600\" font-family=\"sans-serif\" fill=\"");
                AppendXmlEncodedStripControls(sb, textCol.AsSpan());
                sb.Append("\">");
                AppendXmlEncodedStripControls(sb, group.Label.AsSpan());
                sb.Append("</text>");
            }

            sb.Append("</g>");
        }
    }

    private static void AppendShapes(
        StringBuilder sb,
        IReadOnlyList<MermaidLayoutShape> shapes,
        bool fallbackRenderShapeLabels,
        bool useCssVars,
        string defaultTextColor)
    {
        for (int i = 0; i < shapes.Count; i++)
        {
            MermaidLayoutShape shape = shapes[i];
            string fill = ResolveColor(shape.FillToken, TokenNodeBg, useCssVars);
            string stroke = ResolveColor(shape.StrokeToken, TokenNodeBorder, useCssVars);

            sb.Append("<g class=\"morion-mermaid-node\"><path d=\"");
            if (!string.IsNullOrWhiteSpace(shape.PathData))
            {
                AppendXmlEncodedStripControls(sb, shape.PathData.AsSpan());
            }
            else
            {
                AppendFallbackRectPath(sb, shape.X, shape.Y, Math.Max(4, shape.Width), Math.Max(4, shape.Height));
            }

            sb.Append("\" fill=\"");
            AppendXmlEncodedStripControls(sb, fill.AsSpan());
            sb.Append("\" stroke=\"");
            AppendXmlEncodedStripControls(sb, stroke.AsSpan());
            sb.Append("\" stroke-width=\"1.5\" stroke-linejoin=\"round\" />");

            if (fallbackRenderShapeLabels && !string.IsNullOrWhiteSpace(shape.Label))
            {
                AppendMultilineSvgText(
                    sb,
                    shape.Label.AsSpan(),
                    shape.X + (shape.Width * 0.5),
                    shape.Y + (shape.Height * 0.5),
                    13,
                    MermaidTextAnchor.Middle,
                    isBold: false,
                    defaultTextColor);
            }

            sb.Append("</g>");
        }
    }

    private static void AppendFallbackRectPath(StringBuilder sb, double x, double y, double w, double h)
    {
        sb.Append("M ");
        AppendNumber(sb, x);
        sb.Append(' ');
        AppendNumber(sb, y);
        sb.Append(" L ");
        AppendNumber(sb, x + w);
        sb.Append(' ');
        AppendNumber(sb, y);
        sb.Append(" L ");
        AppendNumber(sb, x + w);
        sb.Append(' ');
        AppendNumber(sb, y + h);
        sb.Append(" L ");
        AppendNumber(sb, x);
        sb.Append(' ');
        AppendNumber(sb, y + h);
        sb.Append(" Z");
    }

    private static void AppendTexts(StringBuilder sb, IReadOnlyList<MermaidLayoutText> texts, bool useCssVars)
    {
        for (int i = 0; i < texts.Count; i++)
        {
            MermaidLayoutText text = texts[i];
            if (string.IsNullOrEmpty(text.Text))
            {
                continue;
            }

            string fill = ResolveColor(text.FillToken, TokenText, useCssVars);
            AppendMultilineSvgText(sb, text.Text.AsSpan(), text.X, text.Y, text.FontSize, text.Anchor, text.IsBold, fill);
        }
    }

    private static void AppendMultilineSvgText(
        StringBuilder sb,
        ReadOnlySpan<char> text,
        double x,
        double y,
        double fontSize,
        MermaidTextAnchor anchor,
        bool isBold,
        string fillColor)
    {
        string anchorStr = anchor switch
        {
            MermaidTextAnchor.Start => "start",
            MermaidTextAnchor.End => "end",
            _ => "middle"
        };

        if (text.IndexOfAny('\r', '\n') < 0)
        {
            AppendTextOpenTag(sb, x, y, fontSize, isBold, anchorStr, fillColor);
            AppendXmlEncodedStripControls(sb, text);
            sb.Append("</text>");
            return;
        }

        int lineCount = CountNormalizedLines(text);
        double lineHeight = fontSize * 1.32;
        double startY = y - (((lineCount - 1) * lineHeight) * 0.5);
        AppendTextOpenTag(sb, x, startY, fontSize, isBold, anchorStr, fillColor);

        int lineIdx = 0;
        int pos = 0;
        while (pos <= text.Length)
        {
            int nextBreak = text[pos..].IndexOfAny('\r', '\n');
            ReadOnlySpan<char> lineSpan;
            int advance;
            if (nextBreak < 0)
            {
                lineSpan = text[pos..];
                advance = text.Length - pos + 1;
            }
            else
            {
                lineSpan = text.Slice(pos, nextBreak);
                int breakPos = pos + nextBreak;
                advance = nextBreak + ((text[breakPos] == '\r' && breakPos + 1 < text.Length && text[breakPos + 1] == '\n') ? 2 : 1);
            }

            sb.Append("<tspan x=\"");
            AppendNumber(sb, x);
            sb.Append("\" dy=\"");
            if (lineIdx == 0)
            {
                sb.Append('0');
            }
            else
            {
                AppendNumber(sb, lineHeight);
            }

            sb.Append("\">");
            AppendXmlEncodedStripControls(sb, lineSpan);
            sb.Append("</tspan>");

            lineIdx++;
            pos += advance;
        }

        sb.Append("</text>");
    }

    private static void AppendTextOpenTag(
        StringBuilder sb,
        double x,
        double y,
        double fontSize,
        bool isBold,
        string anchorStr,
        string fillColor)
    {
        sb.Append("<text x=\"");
        AppendNumber(sb, x);
        sb.Append("\" y=\"");
        AppendNumber(sb, y);
        sb.Append("\" font-size=\"");
        AppendNumber(sb, fontSize);
        sb.Append('"');
        if (isBold)
        {
            sb.Append(" font-weight=\"600\"");
        }

        sb.Append(" font-family=\"sans-serif\" text-anchor=\"").Append(anchorStr).Append("\" dominant-baseline=\"central\" fill=\"");
        AppendXmlEncodedStripControls(sb, fillColor.AsSpan());
        sb.Append("\">");
    }

    private static int CountNormalizedLines(ReadOnlySpan<char> text)
    {
        int lines = 1;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                lines++;
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
            }
            else if (c == '\n')
            {
                lines++;
            }
        }

        return lines;
    }

    private static (double Width, double Height) MeasureConnectorLabel(ReadOnlySpan<char> text, double fontSize)
    {
        if (text.IsEmpty)
        {
            return (0.0, fontSize * 1.35);
        }

        int lines = 1;
        double maxWidth = 0.0;
        double curWidth = 0.0;

        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch is '\r' or '\n')
            {
                if (curWidth > maxWidth)
                {
                    maxWidth = curWidth;
                }

                curWidth = 0.0;
                lines++;
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                continue;
            }

            if ((ch >= '\u4E00' && ch <= '\u9FFF') ||
                (ch >= '\u3400' && ch <= '\u4DBF') ||
                (ch >= '\u3000' && ch <= '\u303F') ||
                (ch >= '\u3040' && ch <= '\u30FF') ||
                (ch >= '\uAC00' && ch <= '\uD7AF') ||
                (ch >= '\uFF00' && ch <= '\uFFEF'))
            {
                curWidth += fontSize * 1.02;
            }
            else if (ch is 'W' or 'M' or '@' or '%' or '&')
            {
                curWidth += fontSize * 0.74;
            }
            else if (ch is 'i' or 'l' or 'I' or '1' or '.' or ',' or ':' or ';' or '!' or '|' or ' ' or '\'' or '(' or ')' or '[' or ']')
            {
                curWidth += fontSize * 0.36;
            }
            else
            {
                curWidth += fontSize * 0.58;
            }
        }

        if (curWidth > maxWidth)
        {
            maxWidth = curWidth;
        }

        return (maxWidth, lines * fontSize * 1.38);
    }

    private static MermaidPoint ComputePolylineMidpoint(IReadOnlyList<MermaidPoint> points)
    {
        if (points.Count == 0)
        {
            return new MermaidPoint(0, 0);
        }

        if (points.Count == 1)
        {
            return points[0];
        }

        int mid = points.Count / 2;
        return new MermaidPoint((points[mid - 1].X + points[mid].X) * 0.5, (points[mid - 1].Y + points[mid].Y) * 0.5);
    }

    private static string ResolveColor(string? token, string defaultToken, bool useCssVariables)
    {
        string key = string.IsNullOrWhiteSpace(token)
            ? defaultToken
            : (char.IsWhiteSpace(token[0]) || char.IsWhiteSpace(token[^1]) ? token.Trim() : token);

        if (key.StartsWith("--", StringComparison.Ordinal))
        {
            if (ColorTokenMap.TryGetValue(key, out (string CssVarExpr, string StaticHex) entry))
            {
                return useCssVariables ? entry.CssVarExpr : entry.StaticHex;
            }

            return useCssVariables ? $"var({key}, #64748b)" : "#64748b";
        }

        return key;
    }

    private static void AppendNumber(StringBuilder sb, double value)
    {
        if (value == 0.0)
        {
            sb.Append('0');
            return;
        }

        Span<char> buf = stackalloc char[32];
        if (double.IsFinite(value) && value >= -1_000_000.0 && value <= 1_000_000.0)
        {
            double truncated = Math.Truncate(value);
            if (truncated == value && ((int)truncated).TryFormat(buf, out int intWritten, default, CultureInfo.InvariantCulture))
            {
                sb.Append(buf[..intWritten]);
                return;
            }
        }

        if (value.TryFormat(buf, out int written, "0.##", CultureInfo.InvariantCulture))
        {
            sb.Append(buf[..written]);
        }
        else
        {
            sb.Append(value.ToString("0.##", CultureInfo.InvariantCulture));
        }
    }

    internal static void AppendXmlEncodedStripControls(StringBuilder sb, ReadOnlySpan<char> value)
    {
        if (value.IsEmpty)
        {
            return;
        }

        if (Ascii.IsValid(value))
        {
            int firstSpecial = value.IndexOfAny(XmlSpecialOrControlChars);
            if (firstSpecial < 0)
            {
                sb.Append(value);
                return;
            }

            AppendXmlEncodedAsciiSlow(sb, value, firstSpecial);
            return;
        }

        AppendXmlEncodedUnicodeSlow(sb, value);
    }

    private static void AppendXmlEncodedAsciiSlow(StringBuilder sb, ReadOnlySpan<char> value, int specialIdx)
    {
        int offset = 0;
        while (true)
        {
            if (specialIdx > 0)
            {
                sb.Append(value.Slice(offset, specialIdx));
            }

            int hitPos = offset + specialIdx;
            char c = value[hitPos];
            if (c >= 0x20)
            {
                sb.Append(c switch
                {
                    '&' => "&amp;",
                    '<' => "&lt;",
                    '>' => "&gt;",
                    '"' => "&quot;",
                    _ => "&#39;"
                });
            }

            offset = hitPos + 1;
            if (offset >= value.Length)
            {
                return;
            }

            specialIdx = value[offset..].IndexOfAny(XmlSpecialOrControlChars);
            if (specialIdx < 0)
            {
                sb.Append(value[offset..]);
                return;
            }
        }
    }

    private static void AppendXmlEncodedUnicodeSlow(StringBuilder sb, ReadOnlySpan<char> value)
    {
        int segmentStart = 0;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < 0x20 && c is not ('\t' or '\n' or '\r'))
            {
                if (i > segmentStart)
                {
                    sb.Append(value.Slice(segmentStart, i - segmentStart));
                }

                segmentStart = i + 1;
                continue;
            }

            string? entity = c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\'' => "&#39;",
                _ => null
            };

            if (entity is not null)
            {
                if (i > segmentStart)
                {
                    sb.Append(value.Slice(segmentStart, i - segmentStart));
                }

                sb.Append(entity);
                segmentStart = i + 1;
            }
            else if (c is >= '\u00A0' and <= '\u00FF')
            {
                if (i > segmentStart)
                {
                    sb.Append(value.Slice(segmentStart, i - segmentStart));
                }

                AppendNumericCharEntity(sb, c);
                segmentStart = i + 1;
            }
            else if (char.IsHighSurrogate(c))
            {
                if (i > segmentStart)
                {
                    sb.Append(value.Slice(segmentStart, i - segmentStart));
                }

                if (i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                {
                    AppendNumericCharEntity(sb, char.ConvertToUtf32(c, value[i + 1]));
                    i++;
                }

                segmentStart = i + 1;
            }
            else if (char.IsLowSurrogate(c) || c is '\uFFFE' or '\uFFFF')
            {
                if (i > segmentStart)
                {
                    sb.Append(value.Slice(segmentStart, i - segmentStart));
                }

                segmentStart = i + 1;
            }
        }

        if (segmentStart < value.Length)
        {
            sb.Append(value[segmentStart..]);
        }
    }

    internal static void AppendNumericCharEntity(StringBuilder sb, int codePoint)
    {
        sb.Append("&#");
        Span<char> digits = stackalloc char[16];
        if (codePoint.TryFormat(digits, out int written, default, CultureInfo.InvariantCulture))
        {
            sb.Append(digits[..written]);
        }
        else
        {
            sb.Append(codePoint.ToString(CultureInfo.InvariantCulture));
        }

        sb.Append(';');
    }
}
