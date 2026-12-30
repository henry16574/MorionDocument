using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfSvgVectorRenderer
{
    private sealed class SvgGradientDef
    {
        public bool IsRadial { get; init; }
        public double X1 { get; init; }
        public double Y1 { get; init; }
        public double X2 { get; init; } = 1.0;
        public double Y2 { get; init; }
        public double Cx { get; init; } = 0.5;
        public double Cy { get; init; } = 0.5;
        public double R { get; init; } = 0.5;
        public bool ObjectBoundingBox { get; init; } = true;
        public List<(double Offset, string Hex)> Stops { get; } = [];
    }

    private sealed class SvgAdvancedContext
    {
        public Func<double, string>? RegisterOpacity { get; init; }
        public Func<string, string>? RegisterShading { get; init; }
        public PdfFontFamilyRegistry? FontRegistry { get; init; }
        public Dictionary<string, XElement> ElementsById { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, SvgGradientDef> Gradients { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, SvgPatternDef> Patterns { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, XElement> ClipPaths { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, SvgDropShadowDef> Filters { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, Dictionary<string, string>> CssRules { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> ActivePatternIds { get; } = new(StringComparer.Ordinal);

        public string? ActiveFillGradientId { get; set; }
        public string? ActiveFillPatternId { get; set; }
        public int UseRecursionDepth { get; set; }
        public string? ActiveDashArray { get; set; }
        public int? ActiveLineCap { get; set; }
        public int? ActiveLineJoin { get; set; }
        public double ActiveFillOpacity { get; set; } = 1.0;
        public double ActiveStrokeOpacity { get; set; } = 1.0;
        public bool SuppressFilters { get; set; }
        public string? ForcedShadowColorHex { get; set; }
    }

    [ThreadStatic]
    private static SvgAdvancedContext? t_svgCtx;

    private static SvgAdvancedContext BuildAdvancedContext(
        XElement root,
        Func<double, string>? registerOpacity,
        Func<string, string>? registerShading,
        PdfFontFamilyRegistry? fontRegistry)
    {
        var ctx = new SvgAdvancedContext
        {
            RegisterOpacity = registerOpacity,
            RegisterShading = registerShading,
            FontRegistry = fontRegistry
        };

        foreach (XElement el in root.Descendants())
        {
            string? id = (string?)el.Attribute("id");
            if (!string.IsNullOrWhiteSpace(id))
                ctx.ElementsById[id.Trim()] = el;

            string local = el.Name.LocalName;
            if (local == "style")
            {
                ParseCssBlock(StripCssComments(el.Value), ctx.CssRules);
            }
            else if (local == "pattern" && !string.IsNullOrWhiteSpace(id))
            {
                RegisterPatternElement(el, id.Trim(), ctx);
            }
            else if (local == "clipPath" && !string.IsNullOrWhiteSpace(id))
            {
                ctx.ClipPaths[id.Trim()] = el;
            }
            else if (local == "filter" && !string.IsNullOrWhiteSpace(id))
            {
                RegisterFilterElement(el, id.Trim(), ctx);
            }
            else if (local is "linearGradient" or "radialGradient" && !string.IsNullOrWhiteSpace(id))
            {
                bool radial = local == "radialGradient";
                bool objBBox = !string.Equals((string?)el.Attribute("gradientUnits"), "userSpaceOnUse", StringComparison.OrdinalIgnoreCase);
                var grad = new SvgGradientDef
                {
                    IsRadial = radial,
                    ObjectBoundingBox = objBBox,
                    X1 = ParsePercentOrNum((string?)el.Attribute("x1"), 0.0),
                    Y1 = ParsePercentOrNum((string?)el.Attribute("y1"), 0.0),
                    X2 = ParsePercentOrNum((string?)el.Attribute("x2"), 1.0),
                    Y2 = ParsePercentOrNum((string?)el.Attribute("y2"), 0.0),
                    Cx = ParsePercentOrNum((string?)el.Attribute("cx"), 0.5),
                    Cy = ParsePercentOrNum((string?)el.Attribute("cy"), 0.5),
                    R = ParsePercentOrNum((string?)el.Attribute("r"), 0.5)
                };
                foreach (XElement stop in el.Elements())
                {
                    if (stop.Name.LocalName != "stop") continue;
                    double off = Math.Clamp(ParsePercentOrNum((string?)stop.Attribute("offset"), 0.0), 0.0, 1.0);
                    string? sc = GetStopColor(stop);
                    if (sc is not null) grad.Stops.Add((off, sc));
                }
                if (grad.Stops.Count > 0)
                    ctx.Gradients[id.Trim()] = grad;
            }
        }
        return ctx;
    }

    private static void ParseCssBlock(string css, Dictionary<string, Dictionary<string, string>> target)
    {
        if (string.IsNullOrWhiteSpace(css)) return;
        int i = 0;
        while (i < css.Length)
        {
            int open = css.IndexOf('{', i);
            if (open < 0) break;
            int close = css.IndexOf('}', open + 1);
            if (close < 0) break;

            string selectors = css[i..open].Trim();
            string body = css[(open + 1)..close];
            var decls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string decl in body.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = decl.IndexOf(':');
                if (colon > 0)
                    decls[decl[..colon].Trim()] = decl[(colon + 1)..].Trim();
            }

            foreach (string sel in selectors.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                string key = sel.Trim();
                if (key.Length == 0) continue;
                if (!target.TryGetValue(key, out Dictionary<string, string>? existing))
                {
                    existing = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    target[key] = existing;
                }
                foreach (KeyValuePair<string, string> kv in decls) existing[kv.Key] = kv.Value;
            }
            i = close + 1;
        }
    }

    private static string? GetStopColor(XElement stop)
    {
        string? raw = GetStyleOrAttr(stop, "stop-color");
        return raw is not null ? ParseSvgColor(raw) : "000000";
    }

    private static double ParsePercentOrNum(string? raw, double fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string t = raw.Trim();
        if (t.EndsWith('%'))
            return double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double pct) && double.IsFinite(pct)
                ? pct / 100.0
                : fallback;
        return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v)
            ? v
            : fallback;
    }

    private static string? GetStyleOrAttrAdvanced(XElement el, string name)
    {
        string? direct = GetStyleOrAttr(el, name);
        if (direct is not null) return direct;

        return t_svgCtx is not null ? LookupCssSelectorAttribute(el, name, t_svgCtx) : null;
    }

    private static SvgPaintState MergePaintAdvanced(XElement el, SvgPaintState parent)
    {
        string? fillAttr = GetStyleOrAttrAdvanced(el, "fill");
        string? strokeAttr = GetStyleOrAttrAdvanced(el, "stroke");
        string? strokeWAttr = GetStyleOrAttrAdvanced(el, "stroke-width");
        string? opacityAttr = GetStyleOrAttrAdvanced(el, "opacity");
        string? fillRuleAttr = GetStyleOrAttrAdvanced(el, "fill-rule");

        double? fillColorAlpha = null;
        double? strokeColorAlpha = null;
        string? parsedFill = fillAttr is not null ? ParseSvgColorWithAlpha(fillAttr, out fillColorAlpha) : null;
        string? parsedStroke = strokeAttr is not null ? ParseSvgColorWithAlpha(strokeAttr, out strokeColorAlpha) : null;

        if (t_svgCtx is not null)
        {
            if (fillAttr is not null)
            {
                bool hasUrl = TryExtractUrlId(fillAttr, out string? urlId);
                t_svgCtx.ActiveFillGradientId = hasUrl && urlId is not null && t_svgCtx.Gradients.ContainsKey(urlId) ? urlId : null;
                t_svgCtx.ActiveFillPatternId = hasUrl && urlId is not null && t_svgCtx.Patterns.ContainsKey(urlId) ? urlId : null;
            }

            string? dashAttr = GetStyleOrAttrAdvanced(el, "stroke-dasharray");
            if (dashAttr is not null)
                t_svgCtx.ActiveDashArray = string.Equals(dashAttr.Trim(), "none", StringComparison.OrdinalIgnoreCase) ? null : dashAttr;

            string? capAttr = GetStyleOrAttrAdvanced(el, "stroke-linecap");
            if (capAttr is not null)
            {
                t_svgCtx.ActiveLineCap = capAttr.Trim().ToLowerInvariant() switch
                {
                    "round" => 1,
                    "square" => 2,
                    "butt" => 0,
                    _ => t_svgCtx.ActiveLineCap
                };
            }

            string? joinAttr = GetStyleOrAttrAdvanced(el, "stroke-linejoin");
            if (joinAttr is not null)
            {
                t_svgCtx.ActiveLineJoin = joinAttr.Trim().ToLowerInvariant() switch
                {
                    "round" => 1,
                    "bevel" => 2,
                    "miter" => 0,
                    _ => t_svgCtx.ActiveLineJoin
                };
            }

            string? fillOpAttr = GetStyleOrAttrAdvanced(el, "fill-opacity");
            if (fillOpAttr is not null)
                t_svgCtx.ActiveFillOpacity = Math.Clamp(ParseDimension(fillOpAttr, 1.0), 0.0, 1.0);
            if (fillColorAlpha.HasValue)
                t_svgCtx.ActiveFillOpacity *= fillColorAlpha.Value;

            string? strokeOpAttr = GetStyleOrAttrAdvanced(el, "stroke-opacity");
            if (strokeOpAttr is not null)
                t_svgCtx.ActiveStrokeOpacity = Math.Clamp(ParseDimension(strokeOpAttr, 1.0), 0.0, 1.0);
            if (strokeColorAlpha.HasValue)
                t_svgCtx.ActiveStrokeOpacity *= strokeColorAlpha.Value;
        }

        string? fill = t_svgCtx?.ActiveFillGradientId is not null
            ? (t_svgCtx.Gradients[t_svgCtx.ActiveFillGradientId].Stops[0].Hex)
            : (fillAttr is not null ? parsedFill : parent.FillHex);
        string? stroke = strokeAttr is not null ? parsedStroke : parent.StrokeHex;
        if (t_svgCtx?.ForcedShadowColorHex is string forcedColor)
        {
            t_svgCtx.ActiveFillGradientId = null;
            t_svgCtx.ActiveFillPatternId = null;
            if (fill is not null) fill = forcedColor;
            if (stroke is not null) stroke = forcedColor;
        }
        double strokeW = ParseDimension(strokeWAttr, parent.StrokeWidth);
        double opacity = parent.Opacity * Math.Clamp(ParseDimension(opacityAttr, 1.0), 0.0, 1.0);
        bool evenOdd = fillRuleAttr is not null
            ? string.Equals(fillRuleAttr.Trim(), "evenodd", StringComparison.OrdinalIgnoreCase)
            : parent.EvenOdd;
        return new SvgPaintState(fill, stroke, strokeW, opacity, evenOdd);
    }

    private static bool TryExtractUrlId(string? attr, out string? id)
    {
        id = null;
        if (string.IsNullOrWhiteSpace(attr)) return false;
        int idx = attr.IndexOf("url(#", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;
        int end = attr.IndexOf(')', idx + 5);
        if (end <= idx + 5) return false;
        id = attr[(idx + 5)..end].Trim();
        return id.Length > 0;
    }

    private static void AppendStrokeExtras(StringBuilder sb)
    {
        if (t_svgCtx is null) return;
        if (!string.IsNullOrWhiteSpace(t_svgCtx.ActiveDashArray) &&
            !string.Equals(t_svgCtx.ActiveDashArray.Trim(), "none", StringComparison.OrdinalIgnoreCase))
        {
            List<double> nums = ParseNumberList(t_svgCtx.ActiveDashArray);
            if (nums.Count > 0)
            {
                sb.Append("[ ");
                foreach (double n in nums) sb.Append(Fmt(Math.Max(0.1, n))).Append(' ');
                sb.Append("] 0 d ");
            }
        }
        if (t_svgCtx.ActiveLineCap.HasValue) sb.Append(CultureInfo.InvariantCulture, $"{t_svgCtx.ActiveLineCap.Value} J ");
        if (t_svgCtx.ActiveLineJoin.HasValue) sb.Append(CultureInfo.InvariantCulture, $"{t_svgCtx.ActiveLineJoin.Value} j ");
    }

    private static void EmitClipPath(StringBuilder sb, string clipId)
    {
        if (t_svgCtx is null || !t_svgCtx.ClipPaths.TryGetValue(clipId, out XElement? clipEl)) return;
        bool wrote = false;
        foreach (XElement child in clipEl.Elements())
        {
            if (child.Name.LocalName == "rect")
            {
                double x = AttrNum(child, "x", 0), y = AttrNum(child, "y", 0), w = AttrNum(child, "width", 0), h = AttrNum(child, "height", 0);
                if (w > 0 && h > 0) { sb.Append(CultureInfo.InvariantCulture, $"{Fmt(x)} {Fmt(y)} {Fmt(w)} {Fmt(h)} re "); wrote = true; }
            }
            else if (child.Name.LocalName == "circle")
            {
                double cx = AttrNum(child, "cx", 0), cy = AttrNum(child, "cy", 0), r = AttrNum(child, "r", 0);
                if (r > 0)
                {
                    double k = r * Kappa;
                    sb.Append(CultureInfo.InvariantCulture,
                        $"{Fmt(cx + r)} {Fmt(cy)} m {Fmt(cx + r)} {Fmt(cy + k)} {Fmt(cx + k)} {Fmt(cy + r)} {Fmt(cx)} {Fmt(cy + r)} c {Fmt(cx - k)} {Fmt(cy + r)} {Fmt(cx - r)} {Fmt(cy + k)} {Fmt(cx - r)} {Fmt(cy)} c {Fmt(cx - r)} {Fmt(cy - k)} {Fmt(cx - k)} {Fmt(cy - r)} {Fmt(cx)} {Fmt(cy - r)} c {Fmt(cx + k)} {Fmt(cy - r)} {Fmt(cx + r)} {Fmt(cy - k)} {Fmt(cx + r)} {Fmt(cy)} c h ");
                    wrote = true;
                }
            }
        }
        if (wrote) sb.Append("W n ");
    }

    private static bool EmitRectPathOnly(StringBuilder sb, XElement el)
    {
        double x = AttrNum(el, "x", 0.0), y = AttrNum(el, "y", 0.0), w = AttrNum(el, "width", 0.0), h = AttrNum(el, "height", 0.0);
        if (w <= 0.0 || h <= 0.0) return false;
        double rx = AttrNum(el, "rx", -1.0), ry = AttrNum(el, "ry", -1.0);
        if (rx < 0.0 && ry >= 0.0) rx = ry;
        if (ry < 0.0 && rx >= 0.0) ry = rx;
        rx = Math.Clamp(rx < 0.0 ? 0.0 : rx, 0.0, w * 0.5);
        ry = Math.Clamp(ry < 0.0 ? 0.0 : ry, 0.0, h * 0.5);

        if (rx <= 0.01 && ry <= 0.01)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{Fmt(x)} {Fmt(y)} {Fmt(w)} {Fmt(h)} re ");
        }
        else
        {
            double kx = rx * Kappa, ky = ry * Kappa;
            sb.Append(CultureInfo.InvariantCulture, $"{Fmt(x + rx)} {Fmt(y)} m {Fmt(x + w - rx)} {Fmt(y)} l ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + w - rx + kx)} {Fmt(y)} {Fmt(x + w)} {Fmt(y + ry - ky)} {Fmt(x + w)} {Fmt(y + ry)} c ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + w)} {Fmt(y + h - ry)} l ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + w)} {Fmt(y + h - ry + ky)} {Fmt(x + w - rx + kx)} {Fmt(y + h)} {Fmt(x + w - rx)} {Fmt(y + h)} c ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + rx)} {Fmt(y + h)} l ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x + rx - kx)} {Fmt(y + h)} {Fmt(x)} {Fmt(y + h - ry + ky)} {Fmt(x)} {Fmt(y + h - ry)} c ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x)} {Fmt(y + ry)} l ")
              .Append(CultureInfo.InvariantCulture, $"{Fmt(x)} {Fmt(y + ry - ky)} {Fmt(x + rx - kx)} {Fmt(y)} {Fmt(x + rx)} {Fmt(y)} c h ");
        }
        return true;
    }

    private static void EmitAdvancedShapeWithGradient(
        StringBuilder sb, XElement el, SvgPaintState paint, Func<StringBuilder, XElement, SvgPaintState, bool> pathBuilder)
    {
        if (paint.FillHex is null && paint.StrokeHex is null && t_svgCtx?.ActiveFillGradientId is null && t_svgCtx?.ActiveFillPatternId is null) return;
        var pathBuf = new StringBuilder();
        if (!pathBuilder(pathBuf, el, paint)) return;

        if (TryEmitPatternFill(sb, pathBuf.ToString(), paint,
            AttrNum(el, "x", 0.0), AttrNum(el, "y", 0.0), AttrNum(el, "width", 100.0), AttrNum(el, "height", 100.0)))
        {
            return;
        }

        if (t_svgCtx?.ActiveFillGradientId is string gId && t_svgCtx.RegisterShading is not null &&
            t_svgCtx.Gradients.TryGetValue(gId, out SvgGradientDef? grad))
        {
            double bx = AttrNum(el, "x", 0.0), by = AttrNum(el, "y", 0.0), bw = AttrNum(el, "width", 100.0), bh = AttrNum(el, "height", 100.0);
            string shDict = BuildSvgShadingDict(grad, bx, by, bw, bh);
            string shName = t_svgCtx.RegisterShading(shDict);
            sb.Append("q ").Append(pathBuf).Append(paint.EvenOdd ? "W* n " : "W n ").Append(shName).Append(" sh Q\n");
            if (paint.StrokeHex is not null)
            {
                sb.Append("q ");
                AppendPaintOps(sb, paint with { FillHex = null });
                sb.Append(pathBuf).Append("S Q\n");
            }
            return;
        }

        EmitPathWithPaint(sb, pathBuf.ToString(), paint);
    }

    private static void EmitPathWithAdvancedFill(StringBuilder sb, SvgPaintState paint, string pathOps, double bx = 0.0, double by = 0.0, double bw = 100.0, double bh = 100.0)
    {
        if (TryEmitPatternFill(sb, pathOps, paint, bx, by, bw, bh))
            return;

        if (t_svgCtx?.ActiveFillGradientId is string gId && t_svgCtx.RegisterShading is not null &&
            t_svgCtx.Gradients.TryGetValue(gId, out SvgGradientDef? grad))
        {
            string shDict = BuildSvgShadingDict(grad, bx, by, bw, bh);
            string shName = t_svgCtx.RegisterShading(shDict);
            sb.Append("q ").Append(pathOps).Append(paint.EvenOdd ? "W* n " : "W n ").Append(shName).Append(" sh Q\n");
            if (paint.StrokeHex is not null)
            {
                sb.Append("q ");
                AppendPaintOps(sb, paint with { FillHex = null });
                sb.Append(pathOps).Append("S Q\n");
            }
            return;
        }

        EmitPathWithPaint(sb, pathOps, paint);
    }

    private static string BuildSvgShadingDict(SvgGradientDef grad, double bx, double by, double bw, double bh)
    {
        if (grad.IsRadial)
        {
            double cx = grad.ObjectBoundingBox ? bx + grad.Cx * bw : grad.Cx;
            double cy = grad.ObjectBoundingBox ? by + grad.Cy * bh : grad.Cy;
            double r = grad.ObjectBoundingBox ? grad.R * Math.Max(bw, bh) : grad.R;
            return PdfWriterEngine.BuildRadialGradientShadingDict(cx, cy, 0.0, cx, cy, Math.Max(0.5, r), grad.Stops);
        }

        double x0 = grad.ObjectBoundingBox ? bx + grad.X1 * bw : grad.X1;
        double y0 = grad.ObjectBoundingBox ? by + grad.Y1 * bh : grad.Y1;
        double x1 = grad.ObjectBoundingBox ? bx + grad.X2 * bw : grad.X2;
        double y1 = grad.ObjectBoundingBox ? by + grad.Y2 * bh : grad.Y2;
        return PdfWriterEngine.BuildLinearGradientShadingDict(x0, y0, x1, y1, grad.Stops);
    }

    private static void EmitUseElement(StringBuilder sb, XElement el, SvgPaintState paint, Func<double, string>? registerOpacity) =>
        EmitUseOrSymbolElement(sb, el, paint, registerOpacity);

    private static void EmitTextElement(StringBuilder sb, XElement el, SvgPaintState paint)
    {
        if (t_svgCtx?.FontRegistry is null || paint.FillHex is null) return;
        double baseX = AttrNum(el, "x", 0.0), baseY = AttrNum(el, "y", 0.0);
        double fs = ParseDimension(GetStyleOrAttrAdvanced(el, "font-size"), 12.0);
        if (!double.IsFinite(fs) || fs <= 0.1) fs = 12.0;
        bool bold = string.Equals(GetStyleOrAttrAdvanced(el, "font-weight"), "bold", StringComparison.OrdinalIgnoreCase);
        bool italic = string.Equals(GetStyleOrAttrAdvanced(el, "font-style"), "italic", StringComparison.OrdinalIgnoreCase);
        string? anchor = GetStyleOrAttrAdvanced(el, "text-anchor");

        var lines = new List<List<(string Text, double X, double Y, double Width)>>();
        List<(string Text, double X, double Y, double Width)>? currentLine = null;
        double penX = baseX;
        double currentY = baseY;

        foreach (XNode n in el.Nodes())
        {
            if (n is XText xt && !string.IsNullOrWhiteSpace(xt.Value))
            {
                string txt = xt.Value.Trim();
                double w = t_svgCtx.FontRegistry.MeasureStyledTextWidthPt(txt, fs, null, bold, italic, false);
                if (currentLine is null)
                {
                    currentLine = [];
                    lines.Add(currentLine);
                    penX = baseX;
                    currentY = baseY;
                }
                else
                {
                    penX += fs * 0.25;
                }
                currentLine.Add((txt, penX, currentY, w));
                penX += w;
            }
            else if (n is XElement ts && ts.Name.LocalName == "tspan" && !string.IsNullOrWhiteSpace(ts.Value))
            {
                bool hasExplicitX = ts.Attribute("x") is not null;
                bool hasExplicitY = ts.Attribute("y") is not null;
                double ty = hasExplicitY
                    ? AttrNum(ts, "y", currentY)
                    : (ts.Attribute("dy") is not null ? currentY + AttrNum(ts, "dy", 0.0) : currentY);
                bool startsNewLine = currentLine is null || hasExplicitX || Math.Abs(ty - currentY) > 0.01;
                double tx;
                if (startsNewLine)
                {
                    currentLine = [];
                    lines.Add(currentLine);
                    tx = hasExplicitX ? AttrNum(ts, "x", baseX) : (hasExplicitY ? baseX : penX);
                    currentY = ty;
                }
                else
                {
                    tx = penX + fs * 0.25;
                }

                string txt = ts.Value.Trim();
                double w = t_svgCtx.FontRegistry.MeasureStyledTextWidthPt(txt, fs, null, bold, italic, false);
                currentLine!.Add((txt, tx, ty, w));
                penX = tx + w;
            }
        }

        string? normalizedAnchor = anchor?.Trim().ToLowerInvariant();
        foreach (List<(string Text, double X, double Y, double Width)> line in lines)
        {
            if (line.Count == 0) continue;
            double lineStartX = line[0].X;
            double lineEndX = line[^1].X + line[^1].Width;
            double lineW = Math.Max(0.0, lineEndX - lineStartX);
            double anchorOffset = normalizedAnchor switch
            {
                "middle" => -lineW * 0.5,
                "end" => -lineW,
                _ => 0.0
            };

            foreach (var (txt, rx, ry, _) in line)
            {
                // Flip Y matrix back to upright text inside inverted SVG coordinate frame
                sb.Append(CultureInfo.InvariantCulture,
                    $"q {PdfWriterEngine.FormatColorOp(paint.FillHex, false)}\nBT 1 0 0 -1 {Fmt(rx + anchorOffset)} {Fmt(ry)} Tm\n");
                t_svgCtx.FontRegistry.AppendStyledTextOperators(sb, txt, fs, null, bold, italic, false);
                sb.Append("ET Q\n");
            }
        }
    }

    private static void AppendSvgEllipticalArcCubics(
        StringBuilder sb,
        double x0, double y0, double rxIn, double ryIn, double angleDeg,
        bool largeArcFlag, bool sweepFlag, double x, double y)
    {
        if (Math.Abs(x0 - x) < 1e-6 && Math.Abs(y0 - y) < 1e-6) return;
        double rx = Math.Abs(rxIn), ry = Math.Abs(ryIn);
        if (!double.IsFinite(rx) || !double.IsFinite(ry) || rx <= 1e-6 || ry <= 1e-6)
        {
            sb.Append(CultureInfo.InvariantCulture, $"{Fmt(x)} {Fmt(y)} l ");
            return;
        }
        double phi = angleDeg * Math.PI / 180.0;
        double cosPhi = Math.Cos(phi), sinPhi = Math.Sin(phi);
        double dx2 = (x0 - x) * 0.5, dy2 = (y0 - y) * 0.5;
        double x1p = cosPhi * dx2 + sinPhi * dy2;
        double y1p = -sinPhi * dx2 + cosPhi * dy2;

        double lambda = (x1p * x1p) / (rx * rx) + (y1p * y1p) / (ry * ry);
        if (lambda > 1.0)
        {
            double s = Math.Sqrt(lambda);
            rx *= s; ry *= s;
        }

        double num = Math.Max(0.0, rx * rx * ry * ry - rx * rx * y1p * y1p - ry * ry * x1p * x1p);
        double den = rx * rx * y1p * y1p + ry * ry * x1p * x1p;
        double sq = den > 1e-12 ? Math.Sqrt(num / den) : 0.0;
        if (largeArcFlag == sweepFlag) sq = -sq;

        double cxp = sq * (rx * y1p / ry);
        double cyp = sq * -(ry * x1p / rx);
        double cx = cosPhi * cxp - sinPhi * cyp + (x0 + x) * 0.5;
        double cy = sinPhi * cxp + cosPhi * cyp + (y0 + y) * 0.5;

        double ux = (x1p - cxp) / rx, uy = (y1p - cyp) / ry;
        double vx = (-x1p - cxp) / rx, vy = (-y1p - cyp) / ry;
        double theta1 = VectorAngle(1, 0, ux, uy);
        double dTheta = VectorAngle(ux, uy, vx, vy);
        if (!sweepFlag && dTheta > 0) dTheta -= 2.0 * Math.PI;
        if (sweepFlag && dTheta < 0) dTheta += 2.0 * Math.PI;

        int segments = Math.Max(1, (int)Math.Ceiling(Math.Abs(dTheta) / (Math.PI * 0.5)));
        double delta = dTheta / segments;
        double alpha = (4.0 / 3.0) * Math.Tan(delta * 0.25);

        for (int s = 0; s < segments; s++)
        {
            double t1 = theta1 + s * delta;
            double t2 = t1 + delta;
            double c1 = Math.Cos(t1), s1 = Math.Sin(t1);
            double c2 = Math.Cos(t2), s2 = Math.Sin(t2);

            MapEllipsePoint(cx, cy, rx, ry, cosPhi, sinPhi, c1 - alpha * s1, s1 + alpha * c1, out double p1x, out double p1y);
            MapEllipsePoint(cx, cy, rx, ry, cosPhi, sinPhi, c2 + alpha * s2, s2 - alpha * c2, out double p2x, out double p2y);
            MapEllipsePoint(cx, cy, rx, ry, cosPhi, sinPhi, c2, s2, out double pex, out double pey);
            sb.Append(CultureInfo.InvariantCulture, $"{Fmt(p1x)} {Fmt(p1y)} {Fmt(p2x)} {Fmt(p2y)} {Fmt(pex)} {Fmt(pey)} c ");
        }
    }

    private static void MapEllipsePoint(
        double cx, double cy, double rx, double ry, double cosPhi, double sinPhi,
        double ux, double uy, out double x, out double y)
    {
        x = cx + cosPhi * rx * ux - sinPhi * ry * uy;
        y = cy + sinPhi * rx * ux + cosPhi * ry * uy;
    }

    private static double VectorAngle(double ux, double uy, double vx, double vy)
    {
        double dot = ux * vx + uy * vy;
        double len = Math.Sqrt(ux * ux + uy * uy) * Math.Sqrt(vx * vx + vy * vy);
        double cos = Math.Clamp(len > 1e-12 ? dot / len : 1.0, -1.0, 1.0);
        double ang = Math.Acos(cos);
        return (ux * vy - uy * vx) < 0 ? -ang : ang;
    }
}
