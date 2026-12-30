using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Pdf.Layout;

internal static partial class PdfSvgVectorRenderer
{
    internal sealed record SvgDropShadowDef(
        double Dx,
        double Dy,
        double StdDeviation,
        string ColorHex,
        double Opacity,
        bool IsPureBlur = false);

    private static void RegisterFilterElement(XElement filterEl, string id, SvgAdvancedContext ctx)
    {
        double dx = 0.0;
        double dy = 0.0;
        double stdDev = 0.0;
        string colorHex = "000000";
        double opacity = 0.35;
        bool hasShadowOrColorPrimitive = false;
        bool hasBlur = false;

        foreach (XElement child in filterEl.Elements())
        {
            string local = child.Name.LocalName;
            if (local == "feDropShadow")
            {
                dx = ParseDimension((string?)child.Attribute("dx"), 2.0);
                dy = ParseDimension((string?)child.Attribute("dy"), 2.0);
                stdDev = Math.Max(0.0, ParseDimension((string?)child.Attribute("stdDeviation"), 2.0));
                (colorHex, double floodA) = ParseFilterColorAndAlpha(
                    (string?)child.Attribute("flood-color"), "000000", 1.0);
                double attrOpacity = Math.Clamp(ParseDimension((string?)child.Attribute("flood-opacity"), 0.5), 0.0, 1.0);
                opacity = Math.Clamp(floodA * attrOpacity, 0.02, 1.0);
                hasShadowOrColorPrimitive = true;
            }
            else if (local == "feOffset")
            {
                dx += ParseDimension((string?)child.Attribute("dx"), 0.0);
                dy += ParseDimension((string?)child.Attribute("dy"), 0.0);
                hasShadowOrColorPrimitive = true;
            }
            else if (local == "feGaussianBlur")
            {
                string? sdAttr = (string?)child.Attribute("stdDeviation");
                List<double> nums = ParseNumberList(sdAttr ?? string.Empty);
                stdDev = nums.Count > 0 ? Math.Max(0.0, nums[0]) : Math.Max(0.0, ParseDimension(sdAttr, 2.0));
                hasBlur = true;
            }
            else if (local == "feFlood")
            {
                (colorHex, double floodA) = ParseFilterColorAndAlpha(
                    (string?)child.Attribute("flood-color"), colorHex, 1.0);
                double attrOpacity = Math.Clamp(ParseDimension((string?)child.Attribute("flood-opacity"), 0.45), 0.0, 1.0);
                opacity = Math.Clamp(floodA * attrOpacity, 0.02, 1.0);
                hasShadowOrColorPrimitive = true;
            }
        }

        if (hasShadowOrColorPrimitive)
            ctx.Filters[id] = new SvgDropShadowDef(dx, dy, stdDev, colorHex, opacity, IsPureBlur: false);
        else if (hasBlur && stdDev > 0.0)
            ctx.Filters[id] = new SvgDropShadowDef(0.0, 0.0, stdDev, colorHex, 0.28, IsPureBlur: true);
    }

    private static bool TryResolveElementDropShadow(XElement el, out SvgDropShadowDef shadow)
    {
        shadow = default!;
        string? filterAttr = GetStyleOrAttrAdvanced(el, "filter");
        if (string.IsNullOrWhiteSpace(filterAttr) ||
            string.Equals(filterAttr.Trim(), "none", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (TryExtractUrlId(filterAttr, out string? filterId) &&
            filterId is not null &&
            t_svgCtx is not null &&
            t_svgCtx.Filters.TryGetValue(filterId, out SvgDropShadowDef? defined))
        {
            shadow = defined;
            return true;
        }

        return TryParseCssDropShadow(filterAttr, out shadow);
    }

    private static bool TryParseCssDropShadow(string filterValue, out SvgDropShadowDef shadow)
    {
        shadow = default!;
        int dsIdx = filterValue.IndexOf("drop-shadow(", StringComparison.OrdinalIgnoreCase);
        if (dsIdx < 0) return false;

        int argStart = dsIdx + "drop-shadow(".Length;
        int depth = 1;
        int i = argStart;
        while (i < filterValue.Length && depth > 0)
        {
            if (filterValue[i] == '(') depth++;
            else if (filterValue[i] == ')') depth--;
            i++;
        }
        if (depth != 0) return false;

        string inner = filterValue[argStart..(i - 1)].Trim();
        if (inner.Length == 0) return false;

        List<string> tokens = SplitCssArgsRespectingParens(inner);
        if (tokens.Count < 2) return false;

        double dx = ParseDimension(tokens[0], 0.0);
        double dy = ParseDimension(tokens[1], 0.0);
        double blur = 0.0;
        string colorHex = "000000";
        double opacity = 0.4;

        for (int t = 2; t < tokens.Count; t++)
        {
            string tok = tokens[t];
            if (t == 2 && (char.IsDigit(tok[0]) || tok[0] is '-' or '+' or '.'))
            {
                blur = Math.Max(0.0, ParseDimension(tok, 0.0));
            }
            else
            {
                (colorHex, opacity) = ParseFilterColorAndAlpha(tok, colorHex, opacity);
            }
        }

        // CSS drop-shadow 的第三參數為 blur-radius，近似換算為 SVG stdDeviation (≈ radius * 0.5)
        shadow = new SvgDropShadowDef(dx, dy, blur * 0.5, colorHex, Math.Clamp(opacity, 0.02, 1.0));
        return true;
    }

    private static void EmitDropShadowLayers(
        StringBuilder sb,
        XElement el,
        SvgPaintState paint,
        SvgDropShadowDef shadow,
        Func<double, string> registerOpacity)
    {
        if (t_svgCtx is null) return;

        bool prevSuppress = t_svgCtx.SuppressFilters;
        string? prevForcedColor = t_svgCtx.ForcedShadowColorHex;
        string? prevGrad = t_svgCtx.ActiveFillGradientId;
        string? prevPat = t_svgCtx.ActiveFillPatternId;
        double prevFillOp = t_svgCtx.ActiveFillOpacity;
        double prevStrokeOp = t_svgCtx.ActiveStrokeOpacity;

        if (shadow.IsPureBlur)
        {
            t_svgCtx.SuppressFilters = true;
            t_svgCtx.ActiveFillOpacity = 1.0;
            t_svgCtx.ActiveStrokeOpacity = 1.0;
            try
            {
                double spread = Math.Clamp(shadow.StdDeviation, 0.25, 12.0);
                double r1 = spread * 0.55;
                double r2 = spread * 1.0;
                ReadOnlySpan<(double Ox, double Oy, double Weight)> blurRings =
                [
                    ( r1,  0.0, 0.22), (-r1,  0.0, 0.22), (0.0,  r1, 0.22), (0.0, -r1, 0.22),
                    ( r2 * 0.707,  r2 * 0.707, 0.14), (-r2 * 0.707,  r2 * 0.707, 0.14),
                    ( r2 * 0.707, -r2 * 0.707, 0.14), (-r2 * 0.707, -r2 * 0.707, 0.14)
                ];

                SvgPaintState blurPaint = paint with { Opacity = 1.0 };
                foreach ((double ox, double oy, double weight) in blurRings)
                {
                    double alpha = Math.Clamp(shadow.Opacity * weight * paint.Opacity, 0.01, 0.5);
                    string gs = registerOpacity(alpha);
                    sb.Append(CultureInfo.InvariantCulture,
                        $"q {gs} gs 1 0 0 1 {Fmt(ox)} {Fmt(oy)} cm\n");
                    RenderElementCore(sb, el, blurPaint, null);
                    sb.Append("Q\n");
                }
            }
            finally
            {
                t_svgCtx.SuppressFilters = prevSuppress;
                t_svgCtx.ActiveFillOpacity = prevFillOp;
                t_svgCtx.ActiveStrokeOpacity = prevStrokeOp;
            }
            return;
        }

        t_svgCtx.SuppressFilters = true;
        t_svgCtx.ForcedShadowColorHex = shadow.ColorHex;
        t_svgCtx.ActiveFillGradientId = null;
        t_svgCtx.ActiveFillPatternId = null;
        t_svgCtx.ActiveFillOpacity = 1.0;
        t_svgCtx.ActiveStrokeOpacity = 1.0;

        try
        {
            double spread = Math.Clamp(shadow.StdDeviation, 0.0, 12.0);
            ReadOnlySpan<(double Ox, double Oy, double Weight)> layers = spread > 0.15
                ? [(spread * 0.65, spread * 0.65, 0.25), (-spread * 0.35, spread * 0.35, 0.40), (0.0, 0.0, 0.55)]
                : [(0.0, 0.0, 1.0)];

            SvgPaintState shadowPaint = paint with
            {
                FillHex = paint.FillHex is not null ? shadow.ColorHex : null,
                StrokeHex = paint.StrokeHex is not null ? shadow.ColorHex : null,
                Opacity = 1.0
            };

            foreach ((double ox, double oy, double weight) in layers)
            {
                double alpha = Math.Clamp(shadow.Opacity * weight * paint.Opacity, 0.01, 1.0);
                string gs = registerOpacity(alpha);
                sb.Append(CultureInfo.InvariantCulture,
                    $"q {gs} gs 1 0 0 1 {Fmt(shadow.Dx + ox)} {Fmt(shadow.Dy + oy)} cm\n");
                RenderElementCore(sb, el, shadowPaint, null);
                sb.Append("Q\n");
            }
        }
        finally
        {
            t_svgCtx.SuppressFilters = prevSuppress;
            t_svgCtx.ForcedShadowColorHex = prevForcedColor;
            t_svgCtx.ActiveFillGradientId = prevGrad;
            t_svgCtx.ActiveFillPatternId = prevPat;
            t_svgCtx.ActiveFillOpacity = prevFillOp;
            t_svgCtx.ActiveStrokeOpacity = prevStrokeOp;
        }
    }

    private static (string Hex, double Alpha) ParseFilterColorAndAlpha(
        string? raw,
        string fallbackHex,
        double fallbackAlpha)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return (fallbackHex, fallbackAlpha);

        string s = raw.Trim();
        if (s.StartsWith("rgba(", StringComparison.OrdinalIgnoreCase) && s.EndsWith(')'))
        {
            string[] parts = s[5..^1].Split([',', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 4 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double r) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double g) &&
                double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double b) &&
                double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double a) &&
                double.IsFinite(r) && double.IsFinite(g) && double.IsFinite(b) && double.IsFinite(a))
            {
                byte rb = (byte)Math.Clamp(Math.Round(r), 0, 255);
                byte gb = (byte)Math.Clamp(Math.Round(g), 0, 255);
                byte bb = (byte)Math.Clamp(Math.Round(b), 0, 255);
                string hex = string.Create(CultureInfo.InvariantCulture, $"{rb:X2}{gb:X2}{bb:X2}");
                return (hex, Math.Clamp(a, 0.0, 1.0));
            }
        }

        string? parsed = ParseSvgColor(s);
        return (parsed ?? fallbackHex, fallbackAlpha);
    }

    private static List<string> SplitCssArgsRespectingParens(string text)
    {
        var list = new List<string>();
        int depth = 0;
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (char.IsWhiteSpace(c) && depth == 0)
            {
                if (i > start) list.Add(text[start..i]);
                start = i + 1;
            }
        }
        if (text.Length > start) list.Add(text[start..]);
        return list;
    }
}
